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
Console.WriteLine("All 47 checks passed.");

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
    public bool ProfileReady(MongoId session) => Ready;
    public string ProfileName(MongoId session) => "Synthetic test profile";
    public int Balance(MongoId session) => Coins;
    public (CategoryCard[] Categories, ItemCard[] Items) Catalogue() =>
        ([new("weapons","Weapons"), new("ammo","Ammo")], Items);
    public ItemCard? Option(string id) => Items.FirstOrDefault(x=>x.Id==id);
    public int MailCount(string id,int quantity) => (int)Protocol.EstimateStacks(Option(id)!,quantity);
    public Task<StashCommit> Drop(MongoId session,ItemCard item,int quantity,bool fir,StashDrop drop)
    { Calls++; if(Throw) throw new InvalidOperationException("Synthetic failure"); return Task.FromResult(new StashCommit(true,"Placed","[]")); }
    public Task<int> Give(MongoId session,ItemCard item,int quantity,bool fir)
    {
        Calls++;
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
