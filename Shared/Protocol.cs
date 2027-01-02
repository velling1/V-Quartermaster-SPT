using System.Globalization;
using System.Text.Json;

namespace Quartermaster;

public static class Protocol
{
    public const string CatalogPath = "/singleplayer/quartermaster/v5/catalog";
    public const string DeliverPath = "/singleplayer/quartermaster/v5/deliver";
    public const int Revision = 5;
    public const int MaxDirectStacks = 20;
    public const int MaxQuantity = 100_000_000;
    public const int MaxTarcoinQuantity = 1_000_000;
    public const int MaxMailStacks = 500;

    public static bool TryAmount(string? text, out int amount) =>
        int.TryParse(text?.Replace(",", "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out amount)
        && amount > 0 && amount <= MaxQuantity;

    public static string Number(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
    public static string Number(double n) => n.ToString("N0", CultureInfo.InvariantCulture);

    public static ItemCard[] Filter(ItemCard[] cards, string category, string query)
    {
        query = query.Trim();
        IEnumerable<ItemCard> options = cards.Where(i => category.Length == 0 || i.CategoryId == category || i.CategoryPath.Contains(category, StringComparer.Ordinal));
        if (query.Length != 0)
        {
            var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            options = options.Where(i => words.All(word =>
                i.Name.Contains(word, StringComparison.OrdinalIgnoreCase) ||
                i.ShortName.Contains(word, StringComparison.OrdinalIgnoreCase) ||
                i.Category.Contains(word, StringComparison.OrdinalIgnoreCase) ||
                i.CategoryTrail.Contains(word, StringComparison.OrdinalIgnoreCase) ||
                i.Id.Contains(word, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(i => i.Name.Equals(query, StringComparison.OrdinalIgnoreCase) ||
                    i.ShortName.Equals(query, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(i => i.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                .ThenBy(i => i.Name.Length)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase);
        }
        else options = options.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase);
        return options.ToArray();
    }

    public static long EstimateStacks(ItemCard item, int quantity)
    {
        if (item.Currency == "TC") return 0;
        return item.IsPreset || item.StackSize <= 1
            ? quantity : ((long)quantity + item.StackSize - 1) / item.StackSize;
    }

    public static string? ValidateAmount(ItemCard item, int quantity, int currentTarcoins)
    {
        if (quantity <= 0 || quantity > MaxQuantity) return "Enter a positive quantity up to 100,000,000.";
        if (item.Assembly!=null && quantity>MaxDirectStacks) return "Saved builds are limited to 20 copies per request.";
        if (item.Currency == "TC")
        {
            if (quantity > MaxTarcoinQuantity) return "Add no more than 1,000,000 TarCoins at once.";
            if ((long)currentTarcoins + quantity > int.MaxValue) return "That would exceed the balance limit.";
        }
        else if (EstimateStacks(item, quantity) > MaxMailStacks)
            return "Reduce quantity to 500 mail stacks or fewer.";
        return null;
    }
}

public sealed record ItemCard
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string ShortName { get; init; } = "";
    public string Category { get; init; } = "";
    public string CategoryId { get; init; } = "";
    public string[] CategoryPath { get; init; } = [];
    public string CategoryTrail { get; init; } = "";
    public int StackSize { get; init; } = 1;
    public int Width { get; init; } = 1;
    public int Height { get; init; } = 1;
    public double Price { get; init; }
    public AssemblyPart[]? Assembly { get; init; }
    public bool IsPreset { get; init; }
    public string Currency { get; init; } = "";
}
public sealed record CategoryCard(string Id, string Name, string ParentId = "", int Count = 0);
public sealed record CatalogReply
{
    public bool Ok { get; init; }
    public string Message { get; init; } = "";
    public int Revision { get; init; } = Protocol.Revision;
    public string ServerInstance { get; init; } = "";
    public string ProfileName { get; init; } = "";
    public int TarcoinBalance { get; init; }
    public ItemCard[] Items { get; init; } = [];
    public CategoryCard[] Categories { get; init; } = [];
}
public sealed record StashDrop(string StashId, int? X, int? Y, bool Rotate = false);

public record DeliveryOrder
{
    public string RequestId { get; init; } = "";
    public string ServerInstance { get; init; } = "";
    public string ItemId { get; init; } = "";
    public int Quantity { get; init; }
    public bool FoundInRaid { get; init; }
    public StashDrop? Drop { get; init; }
    public AssemblyPart[]? Assembly { get; init; }
}
public sealed record DeliveryReply
{
    public bool Ok { get; init; }
    public string Message { get; init; } = "";
    public int TarcoinBalance { get; init; }
    public int MailStacks { get; init; }
    public string? StashItemsJson { get; init; }
    public string? StashId { get; init; }
    public bool RequiresRestart { get; init; }
    public string RequestId { get; init; } = "";
}
