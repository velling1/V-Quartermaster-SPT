using Spectre.Console;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Quartermaster;
using Quartermaster.Server;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Utils;

var local = new DefaultHttpContext();
local.Connection.RemoteIpAddress = IPAddress.Loopback;
var accessor = new HttpContextAccessor { HttpContext = local };
var fake = new Backend();
var service = new QuartermasterService(fake, accessor, new TestLog());
var session = new MongoId("000000000000000000000001");
var router = new QuartermasterRouter(new JsonUtil([]), service);
var catalogRaw = (string)await router.HandleStaticAsync(Protocol.CatalogPath, null, session, "");
var catalog = JsonSerializer.Deserialize<CatalogReply>(catalogRaw)!;
Check(catalog.Ok && catalog.Items.Length == 3 && catalog.ServerInstance.Length == 32, "actual SPT router: catalogue");
Check(Protocol.Filter(catalog.Items, "weapons", "test rifle").Length == 1, "token search and category");
Check(Protocol.Filter(catalog.Items, "meds", "rifle").Length == 0, "category exclusion");
Check(Protocol.TryAmount("1,000", out var amount) && amount==1000, "quantity parse");
Check(!Protocol.TryAmount("-1", out _) && !Protocol.TryAmount("999999999", out _), "quantity rejection");
Check(Protocol.EstimateStacks(fake.Items[1], 101)==3, "stack estimates");

Check(!MenuAccess.Block(false,false,false,true,false), "hideout game/world are not a raid");
Check(!MenuAccess.Block(false,false,true,true,false), "confirmed frontend permits stale running game without a raid world");
Check(MenuAccess.Block(false,false,true,false,false), "unknown active lifecycle blocks during loading");
Check(MenuAccess.Block(true,false,false,true,true), "battle UI always blocks");
Check(MenuAccess.Block(false,true,true,true,false), "live running raid world blocks even in inventory");
Check(!MenuAccess.Block(false,true,false,true,true), "stopped world tolerated in confirmed frontend");
Check(MenuAccess.Block(false,true,false,false,true), "stopped world outside confirmed frontend blocks");
Check(MenuAccess.Block(false,true,false,true,false), "unclassified live world blocks");
async Task<DeliveryReply> Send(DeliveryOrder order, QuartermasterRouter? r=null)
{
    var raw=(string)await (r??router).HandleStaticAsync(Protocol.DeliverPath, JsonSerializer.Serialize(order), session, "");
    return JsonSerializer.Deserialize<DeliveryReply>(raw)!;
}

DeliveryOrder Order(string item, int n) => new() { ItemId=item, Quantity=n, RequestId=Guid.NewGuid().ToString("N"), ServerInstance=catalog.ServerInstance };

var rifle=Order("rifle",2);
var receipt=await Send(rifle);
Check(receipt.Ok && receipt.MailStacks==2 && fake.Calls==1, "actual SPT router: preset delivery");
Check((await Send(rifle)).Ok && fake.Calls==1, "same request id is idempotent");
Check(!(await Send(rifle with { Quantity=3 })).Ok && fake.Calls==1, "reused id with altered payload is rejected");
Check(!(await Send(Order("rifle",501))).Ok && fake.Calls==1, "mail cap");
Check(!(await Send(Order("unknown",1))).Ok && fake.Calls==1, "unknown item rejected");
Check(!(await Send(Order("rifle",0))).Ok && fake.Calls==1, "zero quantity rejected");
Check(!(await Send(Order("tc",1_000_001))).Ok && fake.Calls==1, "coin cap");
var tc=await Send(Order("tc",500));
Check(tc.Ok && tc.TarcoinBalance==600 && tc.MailStacks==0 && fake.Calls==2, "TC credits balance, not mail");
fake.Coins=int.MaxValue-5;
Check(!(await Send(Order("tc",10))).Ok && fake.Calls==2, "coin overflow prevented");
fake.Coins=600;
local.Connection.RemoteIpAddress=IPAddress.Parse("10.0.0.20");
Check(!(await Send(Order("tc",1))).Ok && fake.Calls==2, "non-loopback rejected");
local.Connection.RemoteIpAddress=IPAddress.IPv6Loopback;
Check((await Send(Order("tc",1))).Ok && fake.Calls==3, "IPv6 loopback accepted");
fake.Ready=false;
Check(!(await Send(Order("tc",1))).Ok && fake.Calls==3, "no active character rejected");
fake.Ready=true;
var newServer = new QuartermasterRouter(new JsonUtil([]),new QuartermasterService(fake, accessor, new TestLog()));
Check(!(await Send(rifle, newServer)).Ok && fake.Calls==3, "server restart cannot replay old order");
fake.Throw=true;
var failed=Order("rifle",1);
Check(!(await Send(failed)).Ok && fake.Calls==4, "ambiguous backend failure reports uncertainty");
Check(!(await Send(failed)).Ok && fake.Calls==4, "ambiguous delivery not repeated");
fake.Throw=false;
var drop=Order("rifle",1) with { Drop=new StashDrop("stash",2,3) };
Check((await Send(drop)).StashItemsJson=="[]" && fake.Calls==5,"direct drop uses dedicated backend");
Check((await Send(drop)).Ok && fake.Calls==5,"direct drop receipt is idempotent");
Check(!(await Send(drop with { Drop=new StashDrop("stash",3,3) })).Ok && fake.Calls==5,"changed coordinates rejected");
Check(!(await Send(Order("rifle",21) with { Drop=new StashDrop("stash",0,0) })).Ok && fake.Calls==5,"direct stack cap");
Check(!(await Send(Order("tc",1) with { Drop=new StashDrop("stash",0,0) })).Ok && fake.Calls==5,"TC direct drop denied");
fake.Throw=true;
var ambiguousDrop=Order("rifle",1) with { Drop=new StashDrop("stash",0,0) };
Check((await Send(ambiguousDrop)).RequiresRestart && fake.Calls==6,"ambiguous direct drop requires restart");
Check((await Send(ambiguousDrop)).RequiresRestart && fake.Calls==6,"ambiguous direct drop not repeated");
fake.Throw=false;
Check(!(await Send(Order("rifle",1) with { Drop=new StashDrop("stash",0,null) })).Ok && fake.Calls==6,"incomplete coordinates refused");
var map=new int[3,4]; map[0,0]=1;
var size=new StashPlacement.Size(2,1);
Check(StashPlacement.Plan(map,[size],new(0,0,false)) is null,"occupied cell rejected");
Check(StashPlacement.Plan(map,[size],new(-1,0,false)) is null,"negative cell rejected");
Check(StashPlacement.Plan(map,[size],new(3,0,false)) is null,"out-of-bounds rejected");
Check(StashPlacement.Plan(map,[size],new(3,0,true)) is [{X:3,Y:0,Rotate:true}],"rotation fits");
var plan=StashPlacement.Plan(map,[size,size],new(1,0,false));
Check(plan?.Length==2 && plan[0]!=plan[1] && map[0,1]==0,"multi-stack planning is non-mutating");
Check(StashPlacement.Plan(new int[1,2],[size,size],new(0,0,false)) is null,"all or nothing");
var tree=CategoryTree.Build(
    [new("gear","Gear"),new("headwear","Headwear","gear"),new("armor","Armor","gear"),
     new("weapons","Weapons"),new("rifles","Rifles","weapons"),new("assault","Assault rifles","rifles"),
     new("mods","Attachments"),new("sights","Sights","mods"),new("optics","Optics","sights"),
     new("empty","Empty","gear"),new("loop1","Loop","loop2"),new("loop2","Loop","loop1")],
    [new(){Id="helmet",Name="Test helmet"},new(){Id="vest",Name="Test vest"},
     new(){Id="rifle",Name="Test rifle"},new(){Id="scope",Name="Test scope"},
     new(){Id="unknown",Name="Test unlisted"},new(){Id="cycle",Name="Test cyclic"},
     new(){Id="money",Name="Test currency",Currency="RUB"}],
    new Dictionary<string,string>{{"helmet","headwear"},{"vest","armor"},{"rifle","assault"},{"scope","optics"},{"cycle","loop1"}});
Check(tree.Categories.Single(c=>c.Id=="gear").Count==2,"gear root includes helmets and armor");
Check(Protocol.Filter(tree.Items,"headwear","").Single().Id=="helmet","helmet subcategory excludes armor");
Check(Protocol.Filter(tree.Items,"armor","").Single().Id=="vest","armor subcategory excludes helmets");
Check(Protocol.Filter(tree.Items,"rifles","").Single().Id=="rifle","nested weapon category includes descendant");
Check(Protocol.Filter(tree.Items,"assault","").Single().Id=="rifle","deep weapons leaf filter");
Check(Protocol.Filter(tree.Items,"mods","optics").Single().Id=="scope","attachment root and leaf-name search");
Check(Protocol.Filter(tree.Items,"sights","").Single().Id=="scope","nested attachments");
Check(tree.Categories.All(c=>c.Id!="empty"&&c.Id!="loop1"&&c.Id!="loop2"),"empty and cyclic categories omitted");
Check(tree.Categories.Single(c=>c.Id==CategoryTree.OtherId).Count==2,"unlisted and malformed items remain browsable");
Check(!tree.Items.Single(i=>i.Id=="money").CategoryPath.Any(),"currency stays separate");
Check(tree.Items.Single(i=>i.Id=="scope").CategoryPath.SequenceEqual(new[]{"mods","sights","optics"}),"complete category path");
Check(JsonSerializer.Deserialize<ItemCard>(JsonSerializer.Serialize(tree.Items.Single(i=>i.Id=="helmet")))!.CategoryPath.SequenceEqual(new[]{"gear","headwear"}),"hierarchical catalog JSON roundtrip");
var flareTree=CategoryTree.Build(
    [new("blank"," "),new("ammocat","Ammo"),new("emptyloc",""),new("locid","locid")],
    [new(){Id="flare1",Name="Signal flare (red)"},new(){Id="flare2",Name="Signal flare (green)"},
     new(){Id="66d97834d2985e11480d5c1e",Name="Localized name"},new(){Id="med",Name="Medical item"},
     new(){Id="flare3",Name="Signal flare (blue)"}],
    new Dictionary<string,string>{{"flare1","blank"},{"flare2","blank"},{"66d97834d2985e11480d5c1e","blank"},{"med","emptyloc"},{"flare3","locid"}});
Check(flareTree.Categories.Single(x=>x.Id=="blank").Name=="Signal Flares","blank flare category renamed");
Check(flareTree.Categories.Single(x=>x.Id=="blank").Count==3,"flare membership preserved");
Check(flareTree.Categories.Single(x=>x.Id=="locid").Name=="Signal Flares","missing locale ID for flare renamed");
Check(flareTree.Categories.Single(x=>x.Id=="emptyloc").Name=="Other items","other unnamed categories get fallback");
Check(Protocol.Filter(flareTree.Items,"","Signal Flares").Length==4,"renamed category searchable");
Check(Progression.ValidSkill(0)&&Progression.ValidSkill(51)&&!Progression.ValidSkill(-1)&&!Progression.ValidSkill(52),"skill level bounds");
Check(Progression.ValidExperience(0)&&Progression.ValidExperience(int.MaxValue)&&!Progression.ValidExperience(-1),"experience bounds");
Check(Progression.LevelFor(0,[0,100,300])==1&&Progression.LevelFor(100,[0,100,300])==2&&Progression.LevelFor(299,[0,100,300])==2&&Progression.LevelFor(300,[0,100,300])==3,"server-provided XP thresholds");
Check(Progression.ValidStanding(-10)&&Progression.ValidStanding(10)&&!Progression.ValidStanding(double.NaN)&&!Progression.ValidStanding(11),"trader standing bounds");
var edit=new CharacterOrder{Token="snapshot",Experience=200,Skills=[new("Strength",51)],Traders=[new("trader",4,1)],Hideout=[new("area",2)]};
var roundtrip=JsonSerializer.Deserialize<CharacterOrder>(JsonSerializer.Serialize(edit))!;
Check(roundtrip.Token=="snapshot"&&roundtrip.Experience==200&&roundtrip.Skills.Single().Level==51&&roundtrip.Traders.Single().Loyalty==4&&roundtrip.Hideout.Single().Level==2,"progression protocol roundtrip");
local.Connection.RemoteIpAddress=IPAddress.Parse("10.0.0.30");
var characterRouter=new CharacterRouter(new JsonUtil([]),new CharacterService(null!,null!,null!,accessor,null!));
var deniedRead=JsonSerializer.Deserialize<CharacterReply>((string)await characterRouter.HandleStaticAsync(Progression.ReadPath,null,session,""))!;
Check(!deniedRead.Ok&&deniedRead.Message.Contains("Local"),"character read route rejects remote callers");
var deniedSave=JsonSerializer.Deserialize<CharacterReply>((string)await characterRouter.HandleStaticAsync(Progression.SavePath,JsonSerializer.Serialize(edit),session,""))!;
Check(!deniedSave.Ok&&deniedSave.Message.Contains("Local"),"character save route rejects remote callers");
Check(FavoriteDrop.Hit(20,140,0,0,1),"favorite drop at normal scale");
Check(FavoriteDrop.Hit(120,320,80,40,2),"favorite drop in moved scaled window");
Check(!FavoriteDrop.Hit(400,320,80,40,2),"favorite drop excludes catalogue");
Check(!FavoriteDrop.Hit(20,164,0,0,1),"favorite drop excludes next sidebar row");
Check(FavoriteDrop.Target(true,true,true,true)==ItemDropTarget.Favorites,"favorite drop takes priority inside window");
Check(FavoriteDrop.Target(true,true,false,false)==ItemDropTarget.Stash,"outside-window stash drop unchanged");
Check(FavoriteDrop.Target(false,true,true,true)==ItemDropTarget.None,"click is not a favorite drop");
Check(FavoriteDrop.Target(true,false,true,true)==ItemDropTarget.None,"currency is not a favorite drop");
HashSet<string> favorites=[];
Check(FavoriteDrop.Add(favorites,"item")==FavoriteAddResult.Added&&favorites.Contains("item"),"drag adds favorite");
Check(FavoriteDrop.Add(favorites,"item")==FavoriteAddResult.AlreadySaved&&favorites.Count==1,"repeat drop never removes favorite");
var full=Enumerable.Range(0,FavoriteDrop.Limit).Select(x=>x.ToString()).ToHashSet();
Check(FavoriteDrop.Add(full,"new")==FavoriteAddResult.LimitReached&&full.Count==FavoriteDrop.Limit,"favorite capacity unchanged");
Check(FavoriteDrop.HitPage(300,300,0,0,1),"native drop inside open Favorites grid");
Check(!FavoriteDrop.HitPage(300,550,0,0,1),"native drop excludes detail controls");
Check(FavoriteDrop.HitPage(680,640,80,40,2),"native Favorites grid respects moved scaled window");
var missingParts=BuildCart.MissingToQueue(["scope","mount","mount","grip"],[("mount",1),("grip",2)]);
Check(missingParts.Count==2&&missingParts["mount"]==1&&missingParts["scope"]==1,"missing parts counts exclude already queued quantities");
Check(BuildCart.MissingToQueue(["scope","scope"],[("scope",1),("scope",1)]).Count==0,"repeat build import avoids duplicates");
Check(BuildCart.MissingToQueue([],Array.Empty<(string,int)>()).Count==0,"empty build missing list remains empty");
local.Connection.RemoteIpAddress=IPAddress.Loopback;
const string body="111111111111111111111111",mount="222222222222222222222222",optic="333333333333333333333333",plate="444444444444444444444444";
AssemblyPart[] nested=[new(body,-1,""),new(mount,0,"mod_mount"),new(optic,1,"mod_scope")];
AssemblyPart[] carrier=[new(body,-1,""),new(plate,0,"front_plate"),new(plate,0,"back_plate")];
Check(SavedAssembly.Valid(nested),"nested weapon attachment snapshot");
Check(SavedAssembly.Valid(carrier),"same plate template in distinct armor slots");
Check(SavedAssembly.Valid([new(body,-1,"")]),"empty slots can be preserved without default parts");
Check(!SavedAssembly.Valid([new(body,-1,""),new(plate,0,"front_plate"),new(plate,0,"front_plate")]),"duplicate slot rejected");
Check(!SavedAssembly.Valid([new(body,-1,""),new(optic,1,"mod_scope")]),"invalid parent cycle rejected");
Check(!SavedAssembly.Valid([new(body,-1,""),new("invalid",0,"mod_mount")]),"invalid template rejected");
var roundTrip=JsonSerializer.Deserialize<AssemblyPart[]>(JsonSerializer.Serialize(nested));
Check(SavedAssembly.Same(nested,roundTrip)&&SavedAssembly.Key(nested)==SavedAssembly.Key(roundTrip!),"saved assembly round trip");
Check(SavedAssembly.Key(nested)!=SavedAssembly.Key(carrier),"different layouts of one root remain separate");
fake.Items=[..fake.Items,new ItemCard{Id=body,Name="Synthetic slotted item",IsPreset=true}];
var built=Order(body,1) with{Assembly=nested};
var callsBeforeBuild=fake.Calls;
Check((await Send(built)).Ok&&fake.Calls==callsBeforeBuild+1,"custom assembly passed to backend");
Check(SavedAssembly.Same(fake.LastAssembly,nested),"nested assembly preserved by router");
Check((await Send(built)).Ok&&fake.Calls==callsBeforeBuild+1,"same saved assembly retry is idempotent");
Check(!(await Send(built with{Assembly=carrier})).Ok&&fake.Calls==callsBeforeBuild+1,"different assembly rejects reused request id");
Check(!(await Send(Order(body,1) with{Assembly=[new(plate,-1,"")]})).Ok,"assembly root must match requested template");
Check(!(await Send(Order(body,21) with{Assembly=nested})).Ok,"saved build quantity limited");
Check((await Send(Order(body,1) with{Assembly=carrier,Drop=new StashDrop("stash",0,0)})).Ok&&SavedAssembly.Same(fake.LastAssembly,carrier),"plate carrier layout passed through direct stash delivery");
Console.WriteLine("All 99 checks passed.");

static void Check(bool success,string name)
{
    if(!success) throw new Exception("FAIL: "+name);
    Console.WriteLine("PASS: "+name);
}

sealed class Backend : IQuartermasterBackend
{
    public ItemCard[] Items =
    [
        new() { Id="rifle", Name="Test rifle", CategoryId="weapons", Category="Weapons", IsPreset=true },
        new() { Id="ammo", Name="Test ammunition", CategoryId="ammo", Category="Ammo", StackSize=50 },
        new() { Id="tc", Name="TarCoins", Currency="TC", StackSize=1 }
    ];
    public bool Ready=true, Throw;
    public int Coins=100, Calls;
    public AssemblyPart[]? LastAssembly;
    public bool ProfileReady(MongoId session) => Ready;
    public string ProfileName(MongoId session) => "Synthetic test profile";
    public int Balance(MongoId session) => Coins;
    public (CategoryCard[] Categories, ItemCard[] Items) Catalogue() =>
        ([new("weapons","Weapons"), new("ammo","Ammo")], Items);
    public ItemCard? Option(string id) => Items.FirstOrDefault(x=>x.Id==id);
    public int MailCount(string id,int quantity) => (int)Protocol.EstimateStacks(Option(id)!,quantity);
    public Task<StashCommit> Drop(MongoId session,ItemCard item,int quantity,bool fir,StashDrop drop)
    { LastAssembly=item.Assembly; Calls++; if(Throw) throw new InvalidOperationException("Synthetic failure"); return Task.FromResult(new StashCommit(true,"Placed","[]")); }
    public Task<int> Give(MongoId session,ItemCard item,int quantity,bool fir)
    {
        LastAssembly=item.Assembly; Calls++;
        if(Throw) throw new InvalidOperationException("Synthetic failure");
        if(item.Currency=="TC") Coins+=quantity;
        return Task.FromResult((int)Protocol.EstimateStacks(item,quantity));
    }
}
sealed class TestLog : ISptLogger<QuartermasterService>
{
    public void LogWithColor(string data,Color? textColor=null,Color? backgroundColor=null,Exception? ex=null) {}
    public void Success(string data,Exception? ex=null) {}
    public void Error(string data,Exception? ex=null) {}
    public void Warning(string data,Exception? ex=null) {}
    public void Info(string data,Exception? ex=null) {}
    public void Debug(string data,Exception? ex=null) {}
    public void Critical(string data,Exception? ex=null) {}
    public void Log(LogLevel level,string data,Color? textColor=null,Color? backgroundColor=null,Exception? ex=null) {}
    public bool IsLogEnabled(LogLevel level)=>false;
}
