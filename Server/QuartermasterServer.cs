using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Web.Models.Profiles;
using SPTarkov.Server.Web.Services;
using Version = SemanticVersioning.Version;
using Range = SemanticVersioning.Range;

namespace Quartermaster.Server;

public sealed class QuartermasterMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.mikkel.quartermaster";
    public string Name { get; init; } = "Quartermaster";
    public string Author { get; init; } = "velling";
    public List<string>? Contributors { get; init; }
    public Version Version { get; init; } = new("0.4.4");
    public Range SptVersion { get; init; } = new("5.0.1");
    public bool HasPrepatcher { get; init; }
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, Range>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
}

public sealed record ServerDeliveryOrder : DeliveryOrder, IRequestData;

[Injectable(TypePriority = OnLoadOrder.Routers)]
public sealed class QuartermasterRouter(JsonUtil jsonUtil, QuartermasterService service) : StaticRouter(jsonUtil,
[
    new RouteAction<EmptyRequestData>(Protocol.CatalogPath,
        (url, info, session, output, ct) => ValueTask.FromResult(service.Catalog(session))),
    new RouteAction<ServerDeliveryOrder>(Protocol.DeliverPath,
        async (url, info, session, output, ct) => await service.DeliverAsync(session, info))
]) { }

public interface IQuartermasterBackend
{
    bool ProfileReady(MongoId session);
    string ProfileName(MongoId session);
    int Balance(MongoId session);
    (CategoryCard[] Categories, ItemCard[] Items) Catalogue();
    ItemCard? Option(string id);
    int MailCount(string id, int quantity);
    Task<int> Give(MongoId session, ItemCard item, int quantity, bool fir);
    Task<StashCommit> Drop(MongoId session, ItemCard item, int quantity, bool fir, StashDrop drop);
}

[Injectable(InjectionType.Singleton)]
public sealed partial class SptQuartermasterBackend(ItemGiveService giveService, TarcoinStoreService coins, SaveServer saves,
    SPTarkov.Server.Core.Helpers.Profile.InventoryHelper inventoryHelper,
    SPTarkov.Server.Core.Helpers.Items.ItemHelper itemHelper,
    SPTarkov.Server.Core.Helpers.Items.PresetHelper presetHelper,
    SPTarkov.Server.Core.Utils.Cloners.ICloner cloner, JsonUtil jsonUtil,
    SPTarkov.Server.Core.Models.Spt.Tables.TemplateTable templateTable,
    SPTarkov.Server.Core.Services.Locales.LocaleService localeService, MailSendService mailSendService)
    : IQuartermasterBackend
{
    private static readonly Dictionary<string, string> CurrencyIds = new()
    {
        [ItemTpl.MONEY_ROUBLES.ToString()] = "RUB",
        [ItemTpl.MONEY_DOLLARS.ToString()] = "USD",
        [ItemTpl.MONEY_EUROS.ToString()] = "EUR",
        [ItemTpl.MONEY_TARCOIN.ToString()] = "TC"
    };

    private static ItemCard ToCard(GiveItemOption item) => new()
    {
        Id = item.Tpl,
        Name = item.Name,
        ShortName = item.ShortName,
        Category = item.Category,
        CategoryId = item.RootCategoryId,
        StackSize = item.StackMaxSize,
        Width = item.Width,
        Height = item.Height,
        Price = item.Price,
        IsPreset = item.IsPreset,
        Currency = CurrencyIds.GetValueOrDefault(item.Tpl, "")
    };

    public bool ProfileReady(MongoId session) =>
        saves.ProfileExists(session) && saves.GetProfile(session).CharacterData?.PmcData?.Info is not null;

    public string ProfileName(MongoId session) =>
        saves.GetProfile(session).CharacterData?.PmcData?.Info?.Nickname ?? "Your PMC";

    public int Balance(MongoId session) => coins.GetBalance(session);

    public (CategoryCard[] Categories, ItemCard[] Items) Catalogue()
    {
        var roots = giveService.Categories.Select(c => new CategoryCard(c.Id, c.Name)).ToArray();
        // Empty category ID also includes items outside the handbook.
        var entries = roots.SelectMany(c => giveService.Search(null, c.Id, int.MaxValue))
            .Concat(giveService.Search(null, "", int.MaxValue))
            .Concat(CurrencyIds.Keys.Select(giveService.GetOption).OfType<GiveItemOption>())
            .DistinctBy(i => i.Tpl)
            .Select(ToCard).ToArray();
        // The built-in Give service exposes roots only. Preserve the actual handbook's complete
        // parent/child hierarchy, including categories added by other installed mods.
        var locale=localeService.GetLocaleDb();
        var categories=(templateTable.Handbook.Categories??[]).Select(c=>new CategoryCard(
            c.Id.ToString(),locale.GetValueOrDefault(c.Id.ToString())??c.Id.ToString(),c.ParentId?.ToString()??""))
            .Concat(roots).ToArray();
        var leaves=(templateTable.Handbook.Items??[]).GroupBy(x=>x.Id.ToString(),StringComparer.Ordinal)
            .ToDictionary(g=>g.Key,g=>g.First().ParentId.ToString(),StringComparer.Ordinal);
        return CategoryTree.Build(categories,entries,leaves);
    }

    public ItemCard? Option(string id) => giveService.GetOption(id) is { } option ? ToCard(option) : null;

    public int MailCount(string id, int quantity) => giveService.CountMailItems(new GiveItemLine(id, quantity));

    public Task<int> Give(MongoId session, ItemCard item, int quantity, bool fir) =>
        item.Assembly!=null?GiveAssembly(session,item,quantity,fir):giveService.GiveAsync(session, [new GiveItemLine(item.Id, quantity)],
            $"V'S QUARTERMASTER DELIVERY: {item.Name} x{Protocol.Number(quantity)}", fir && item.Currency.Length == 0);
}

[Injectable(InjectionType.Singleton)]
public sealed class QuartermasterService(
    IQuartermasterBackend backend,
    IHttpContextAccessor http,
    ISptLogger<QuartermasterService> log)
{
    private readonly SemaphoreSlim _deliveryGate = new(1, 1);
    private readonly string _instance = Guid.NewGuid().ToString("N");
    // SPT retries transport failures. Store receipts so a retried order is never applied twice
    // while this server session is running. Nothing is written outside SPT's official save service.
    private readonly Dictionary<(MongoId Session, Guid Request), (DeliveryOrder Order, DeliveryReply Reply)> _receipts = [];
    private readonly Queue<(MongoId Session, Guid Request)> _receiptOrder = new();

    private bool IsLocal()
    {
        var address = http.HttpContext?.Connection.RemoteIpAddress;
        if (address?.IsIPv4MappedToIPv6 == true) address = address.MapToIPv4();
        return address is not null && IPAddress.IsLoopback(address);
    }

    private static string Json<T>(T value) => JsonSerializer.Serialize(value);

    public string Catalog(MongoId session)
    {
        if (!IsLocal()) return Json(new CatalogReply { Message = "Quartermaster only accepts local loopback connections." });
        if (!backend.ProfileReady(session)) return Json(new CatalogReply { Message = "Create or select your offline PMC profile first." });
        try
        {
            var (categories, entries) = backend.Catalogue();
            return Json(new CatalogReply
            {
                Ok = true,
                Message = "Connected to local SPT.",
                ServerInstance = _instance,
                ProfileName = backend.ProfileName(session),
                TarcoinBalance = backend.Balance(session),
                Items = entries,
                Categories = categories
            });
        }
        catch (Exception ex)
        {
            log.Error($"[Quartermaster] Catalogue failed: {ex}");
            return Json(new CatalogReply { Message = "Catalogue failed. See the SPT server log." });
        }
    }

    public async Task<string> DeliverAsync(MongoId session, ServerDeliveryOrder request)
    {
        if (!IsLocal()) return Json(Fail(request, "Local connections only."));
        if (request.ServerInstance != _instance)
            return Json(Fail(request, "The server restarted. Check Messenger and balance, then refresh before sending again."));
        if (!Guid.TryParseExact(request.RequestId, "N", out var id))
            return Json(Fail(request, "Invalid request ID."));
        if (!backend.ProfileReady(session)) return Json(Fail(request, "No active local PMC profile."));
        await _deliveryGate.WaitAsync();
        try
        {
            var key = (session, id);
            if (_receipts.TryGetValue(key, out var saved))
            {
                if (saved.Order.ItemId != request.ItemId || saved.Order.Quantity != request.Quantity ||
                    saved.Order.FoundInRaid != request.FoundInRaid || saved.Order.Drop != request.Drop || !SavedAssembly.Same(saved.Order.Assembly,request.Assembly))
                    return Json(Fail(request, "Request ID already belongs to a different delivery."));
                return Json(saved.Reply);
            }

            DeliveryReply reply;
            try
            {
                var card = backend.Option(request.ItemId);
                if (card is null) return Json(Fail(request, "Item not available in the server catalogue."));
                if(request.Assembly!=null)
                {
                    if(!SavedAssembly.Valid(request.Assembly)||request.Assembly[0].Template!=card.Id||card.Currency.Length!=0)
                        return Json(Fail(request,"Invalid saved attachment layout."));
                    if(request.Quantity>Protocol.MaxDirectStacks)
                        return Json(Fail(request,"Saved builds are limited to 20 copies per request."));
                    card=card with {Assembly=request.Assembly,IsPreset=true,StackSize=1};
                }
                var validation = Protocol.ValidateAmount(card, request.Quantity, backend.Balance(session));
                if (validation is not null) return Json(Fail(request, validation));
                if (backend.MailCount(card.Id, request.Quantity) > ItemGiveService.MaxItemsPerDelivery)
                    return Json(Fail(request, "Too many mail stacks. Reduce the amount."));

                if (request.Drop is { } drop)
                {
                    if (card.Currency == "TC") return Json(Fail(request, "TarCoins must be credited to the balance."));
                    if (Protocol.EstimateStacks(card, request.Quantity) > Protocol.MaxDirectStacks)
                        return Json(Fail(request, "Direct drops are limited to 20 stacks. Use Messenger for larger quantities."));
                    if (string.IsNullOrWhiteSpace(drop.StashId) || drop.X.HasValue != drop.Y.HasValue)
                        return Json(Fail(request, "Invalid stash target."));
                    var commit = await backend.Drop(session, card, request.Quantity, request.FoundInRaid, drop);
                    reply = new DeliveryReply
                    {
                        Ok = commit.Ok, RequestId = request.RequestId,
                        Message = commit.Message, TarcoinBalance = backend.Balance(session),
                        StashId = drop.StashId, StashItemsJson = commit.ItemsJson,
                        RequiresRestart = commit.RequiresRestart
                    };
                }
                else
                {
                    var count = await backend.Give(session, card, request.Quantity, request.FoundInRaid);
                    var message = card.Currency == "TC"
                        ? $"+{Protocol.Number(request.Quantity)} TarCoins added."
                        : $"Sent {Protocol.Number(request.Quantity)} × {card.Name}. Collect via Messenger → System.";
                    reply = new DeliveryReply
                    {
                        Ok = true,
                        RequestId = request.RequestId,
                        Message = message,
                        TarcoinBalance = backend.Balance(session),
                        MailStacks = count
                    };
                }
                if (reply.Ok) log.Info($"[Quartermaster] Local delivery completed: {card.Id} x{request.Quantity}");
            }
            catch (InvalidAssemblyException ex)
            {
                reply=Fail(request,ex.Message);
            }
            catch (Exception ex)
            {
                // In case a save or notification failed after the mutation, don't retry automatically.
                log.Error($"[Quartermaster] Delivery failed or partially completed: {ex}");
                reply = request.Drop is null
                    ? Fail(request, "Delivery could not be confirmed. Check Messenger / balance before sending again.")
                    : Fail(request, "Stash delivery could not be confirmed. Restart the game before doing more inventory operations.") with { RequiresRestart = true };
            }
            _receipts[key] = (request, reply);
            _receiptOrder.Enqueue(key);
            if (_receiptOrder.Count > 2048) _receipts.Remove(_receiptOrder.Dequeue());
            return Json(reply);
        }
        finally { _deliveryGate.Release(); }
    }

    private static DeliveryReply Fail(DeliveryOrder request, string reason) =>
        new() { RequestId = request.RequestId, Message = reason };
}
