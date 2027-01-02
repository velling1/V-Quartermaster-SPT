using System.Text.Json;
using UnityEngine;

namespace Quartermaster.Client;

internal sealed partial class Overlay
{
    private enum Section{Catalogue,Favorites,Currency,Cart,Loadouts,Character,History,Settings}
    private Section _section;
    private HashSet<string> _favorites=new(StringComparer.Ordinal);
    private sealed record CartLine(string Id,string Template,int Quantity,bool Fir,AssemblyPart[]? Assembly=null);
    private sealed record SavedList(string Name,CartLine[] Items);
    private readonly List<CartLine> _cart=[];
    private List<SavedList> _loadouts=[];
    private readonly List<string> _history=[];
    private string _listName="";
    private string? _pendingLine;
    private bool _bulkSending,_capturingKey;
    private int _listPage;
    private bool _listMutated;
    private ItemCard? _inspect;
    private string? _nativeFavoriteTemplate;
    private bool NativeFavoriteActive=>_nativeFavoriteTemplate!=null&&Input.GetMouseButton(0);
    internal bool IsFavoriteDropPoint(Vector2 mouse)=>Open&&!Locked&&(OverFavorites(mouse)||
        _section==Section.Favorites&&FavoriteDrop.HitPage(mouse.x,mouse.y,_x,_y,_scale));
    internal void BeginNativeFavorite(string template)
    {
        if(!Open||Locked)return;
        _nativeFavoriteTemplate=template;
    }
    internal void NativeFavoriteFailed()=>Status("Could not save this attached item layout; original item unchanged.");
    internal void EndNativeFavorite(){_nativeFavoriteTemplate=null;}
    internal void AcceptNativeFavorite(string template,AssemblyPart[]? assembly)
    {
        if(assembly!=null){SaveBuild(assembly);return;}
        var item=_items.FirstOrDefault(x=>x.Id==template&&x.Currency.Length==0);
        if(item==null){Status("That stash item is not available in the Quartermaster catalogue.");return;}
        AddFavoriteFromDrag(item);
    }
    internal bool CapturingKey=>_capturingKey;
    private bool ItemSection=>_section is Section.Catalogue or Section.Favorites or Section.Currency;

    private void InitCollections()
    {
        InitAssemblyFavorites();
        _favorites=Plugin.Favorites.Value.Split(',',StringSplitOptions.RemoveEmptyEntries).Take(FavoriteDrop.Limit).ToHashSet(StringComparer.Ordinal);
        try{_loadouts=(JsonSerializer.Deserialize<List<SavedList>>(Plugin.Loadouts.Value)??[]).Where(x=>x!=null&&x.Items!=null&&x.Items.Length<=40).Take(30).ToList();}
        catch{_loadouts=[];}
    }
    private void Favorite(ItemCard item)
    {
        if(item.Assembly!=null){if(_savedAssemblies.Remove(item.Id)){SaveAssemblyFavorites();RefreshResults();}else SaveBuild(item.Assembly);return;}
        if(!_favorites.Remove(item.Id)&&FavoriteDrop.Add(_favorites,item.Id)==FavoriteAddResult.LimitReached)
        {Status("Favorite limit reached.");return;}
        PersistFavorites();
    }
    private void PersistFavorites()
    {
        Plugin.Favorites.Value=string.Join(",",_favorites);
        if(_section==Section.Favorites)RefreshResults();
    }
    private bool OverFavorites(Vector2 mouse)=>FavoriteDrop.Hit(mouse.x,mouse.y,_x,_y,_scale);
    private void AddFavoriteFromDrag(ItemCard item)
    {
        if(item.Assembly!=null){SaveBuild(item.Assembly);return;}
        switch(FavoriteDrop.Add(_favorites,item.Id))
        {
            case FavoriteAddResult.Added:
                PersistFavorites();Status("Added to Favorites: "+item.Name,true);break;
            case FavoriteAddResult.AlreadySaved:
                Status(item.Name+" is already in Favorites.",true);break;
            case FavoriteAddResult.LimitReached:
                Status("Favorite limit reached.");break;
        }
    }
    private void SelectSection(Section section)
    {
        if(_section==section)return;
        CancelInteraction();_inspect=null;_capturingKey=false;_section=section;_currencyTab=section==Section.Currency;_listPage=0;
        if(section is Section.Catalogue or Section.Favorites){_category="";_query="";RefreshResults();}
        if(section==Section.Character&&_character==null&&!Busy)LoadCharacter();
    }
    private void Sidebar()
    {
        Surface(new Rect(8,76,128,562),Panel,Edge,12);
        var tabs=new (Section Id,string Label)[]{(Section.Catalogue,"Catalogue"),(Section.Favorites,"Favorites"),(Section.Currency,"Currency"),(Section.Cart,"Cart"),(Section.Loadouts,"Loadouts"),(Section.Character,"Character"),(Section.History,"History"),(Section.Settings,"Settings")};
        for(int i=0;i<tabs.Length;i++)
        {
            var t=tabs[i];
            var r=t.Id==Section.Favorites?new Rect(FavoriteDrop.X,FavoriteDrop.Y,FavoriteDrop.Width,FavoriteDrop.Height):new Rect(14,86+i*42,116,36);
            bool target=t.Id==Section.Favorites&&((_dragging&&_candidate is {Currency.Length:0})||NativeFavoriteActive);
            bool hovered=target&&OverFavorites(ScreenMouse);
            string label=target?(hovered?"Release to add":"Drop here"):t.Label+(t.Id==Section.Cart&&_cart.Count>0?" ("+_cart.Count+")":"");
            if(target)
            {
                Surface(r,hovered?AccentFill:Selected,hovered?AccentText:Accent,8);
                Label(r,label,12,hovered?Ink:AccentText,bold:true,center:true);
            }
            else
            {
                if(Button(r,label,_section==t.Id?"rowOn":"row",enabled:!Locked&&!_dragging&&!NativeFavoriteActive,font:12))SelectSection(t.Id);
                if(_section==t.Id)Rounded(new Rect(r.x+2,r.y+8,3,20),Accent,1.5f);
            }
        }
        Label(new Rect(18,580,108,20),"SPT 5.0.1",11,Muted,center:true);
        Label(new Rect(18,603,108,20),"v0.4.2",11,Muted,center:true);
    }
    private void AddCart(ItemCard item,string amount,bool fir)
    {
        if(!CanOrder||item.Currency=="TC")return;
        if(!Protocol.TryAmount(amount,out var n)){Status("Enter a valid quantity.");return;}
        var validation=Protocol.ValidateAmount(item,n,_tarcoins);
        if(validation!=null){Status(validation);return;}
        if(_cart.Count>=40){Status("Cart limit: 40 lines.");return;}
        _cart.Add(new(Guid.NewGuid().ToString("N"),item.Id,n,fir,item.Assembly));Status("Added "+item.Name+" × "+Protocol.Number(n)+" to cart.",true);
    }
    private void TickBulk()
    {
        if(!_bulkSending||!CanOrder)return;
        if(_cart.Count==0){_bulkSending=false;Status("Cart delivered. Collect items in Messenger.",true);return;}
        var line=_cart[0];
        var item=ResolveCart(line);
        if(item==null){_bulkSending=false;Status("Cart contains an unavailable item. Remove it before continuing.");return;}
        Send(item,line.Quantity.ToString(),line.Fir);
        if(_deliveryTask!=null)_pendingLine=line.Id;
        else _bulkSending=false;
    }
    private void TrackReceipt(DeliveryReply reply)
    {
        if(reply.Ok&&_pending!=null)
        {
            string item=_items.FirstOrDefault(i=>i.Id==_pending.ItemId)?.Name??_pending.ItemId;
            _history.Insert(0,DateTime.Now.ToString("HH:mm")+"  •  "+Protocol.Number(_pending.Quantity)+" × "+item+"  /  "+(_pendingTarget!=null?"Stash":item.Contains("TarCoin",StringComparison.OrdinalIgnoreCase)?"Balance":"Messenger"));
            if(_history.Count>100)_history.RemoveAt(_history.Count-1);
            if(_pendingLine!=null)_cart.RemoveAll(x=>x.Id==_pendingLine);
        }
        if(!reply.Ok||reply.RequiresRestart||_restartRequired)_bulkSending=false;
        _pendingLine=null;
    }
    private void CartPanel()
    {
        Label(new Rect(16,112,688,28),"Items will be sent in sequence via Messenger.",13,Muted);
        if(_cart.Count==0)Empty(new Rect(16,148,688,392),"Cart is empty","Add items from the catalogue or load a saved list.");
        else ListRows(_cart.Count,151,(i,r)=>
        {
            var line=_cart[i];var item=ResolveCart(line);
            Surface(r,Card,Edge,9);
            if(item!=null)DrawIcon(new Rect(r.x+4,r.y+3,52,r.height-6),item);
            Label(new Rect(r.x+62,r.y,390,r.height),item?.Name??"Unavailable item",13,Ink);
            Label(new Rect(r.x+457,r.y,136,r.height),"× "+Protocol.Number(line.Quantity),13,AccentText,bold:true,center:true);
            if(Button(new Rect(r.x+608,r.y+5,70,r.height-10),"Remove",enabled:!Busy&&!_bulkSending&&_pendingLine!=line.Id,font:11))
            {_cart.RemoveAt(i);_listMutated=true;}
        });
        _listName=Field(new Rect(16,550,340,36),_listName,"Name your saved loadout",false,!Busy,"qm-loadout-name");
        if(Button(new Rect(366,550,338,36),"Save cart as loadout",enabled:!Busy&&!_bulkSending&&_cart.Count>0&&!string.IsNullOrWhiteSpace(_listName)))
        {
            string name=_listName.Trim();if(name.Length>50)name=name[..50];
            var existing=_loadouts.FindIndex(l=>l.Name.Equals(name,StringComparison.OrdinalIgnoreCase));
            if(existing>=0)_loadouts[existing]=new(name,_cart.ToArray());
            else if(_loadouts.Count<30)_loadouts.Add(new(name,_cart.ToArray()));
            else {Status("Saved loadout limit reached.");return;}
            PersistLists();Status("Saved loadout: "+name,true);
        }
        if(Button(new Rect(16,596,142,38),"Clear cart",enabled:!Busy&&!_bulkSending&&_cart.Count>0)){_cart.Clear();_listPage=0;}
        if(Button(new Rect(428,596,276,38),_bulkSending?"Stop after current item":"Deliver all to Messenger","primary",enabled:_bulkSending||CanOrder&&_cart.Count>0))
        {
            if(_bulkSending){_bulkSending=false;Status("Stopped after current receipt.");}
            else {_bulkSending=true;TickBulk();}
        }
    }
    private void PersistLists()=>Plugin.Loadouts.Value=JsonSerializer.Serialize(_loadouts);
    private void LoadoutPanel()
    {
        Label(new Rect(16,112,688,28),"Saved item lists • load into your cart for repeat deliveries",13,Muted);
        if(_loadouts.Count==0)Empty(new Rect(16,148,688,480),"No saved loadouts","Build your item cart, name it, then choose Save cart as loadout.");
        else ListRows(_loadouts.Count,151,(i,r)=>
        {
            var list=_loadouts[i];Surface(r,Card,Edge,9);
            Label(new Rect(r.x+12,r.y,310,r.height),list.Name,14,Ink,bold:true);
            Label(new Rect(r.x+326,r.y,112,r.height),list.Items.Length+" lines",12,Muted,center:true);
            if(Button(new Rect(r.x+445,r.y+6,150,r.height-12),"Load into cart",enabled:!Busy&&!_bulkSending&&_cart.Count+list.Items.Length<=40))
            {
                _cart.AddRange(list.Items.Select(x=>x with {Id=Guid.NewGuid().ToString("N")}));
                SelectSection(Section.Cart);Status("Loaded "+list.Name+" into cart.",true);_listMutated=true;
            }
            if(Button(new Rect(r.x+602,r.y+6,76,r.height-12),"Delete",enabled:!Busy,font:11)){_loadouts.RemoveAt(i);PersistLists();_listMutated=true;}
        });
    }
    private void HistoryPanel()
    {
        Label(new Rect(16,112,688,28),"Successful deliveries this game session",13,Muted);
        if(_history.Count==0)Empty(new Rect(16,148,688,480),"No deliveries yet","Completed deliveries will appear here.");
        else ListRows(_history.Count,151,(i,r)=>{Surface(r,Card,Edge,8);Label(new Rect(r.x+12,r.y+3,r.width-24,r.height-6),_history[i],13,Ink,wrap:true);});
    }
    private void ListRows(int count,float y,Action<int,Rect> draw)
    {
        const int rows=7;int last=Math.Max(0,count-rows);_listPage=Math.Clamp(_listPage,0,last);
        if(Event.current.type==EventType.ScrollWheel&&new Rect(16,y,688,350).Contains(Event.current.mousePosition))
        {_listPage=Math.Clamp(_listPage+Math.Sign(Event.current.delta.y),0,last);Event.current.Use();}
        _listMutated=false;
        for(int i=0;i<rows&&i+_listPage<count&&!_listMutated;i++)draw(i+_listPage,new Rect(16,y+50*i,688,46));
        if(Button(new Rect(240,506,40,30),"‹",enabled:_listPage>0,font:18))_listPage=Math.Max(0,_listPage-rows);
        Label(new Rect(285,506,150,30),count==0?"No entries":(_listPage+1)+"–"+Math.Min(count,_listPage+rows)+" / "+count,12,Muted,center:true);
        if(Button(new Rect(440,506,40,30),"›",enabled:_listPage<last,font:18))_listPage=Math.Min(last,_listPage+rows);
    }
    private void SettingsPanel()
    {
        Surface(new Rect(16,112,688,100),Panel,Edge,12);
        Label(new Rect(30,120,420,30),"Menu shortcut",16,Ink,bold:true);
        Label(new Rect(30,151,430,45),"Change the key that opens and closes Quartermaster.",12,Muted,wrap:true);
        if(Button(new Rect(496,140,192,42),_capturingKey?"Press a key…":Plugin.ToggleKey.Value.ToString(),"primary"))
        {_capturingKey=true;GUI.FocusControl(null);}
        if(_capturingKey&&Event.current.type==EventType.KeyDown)
        {
            var key=Event.current.keyCode;
            if(key!=KeyCode.None)
            {
                if(key!=KeyCode.Escape){Plugin.ToggleKey.Value=key;Status("Menu key set to "+key,true);}
                _capturingKey=false;Event.current.Use();
            }
        }
        Surface(new Rect(16,224,688,110),Panel,Edge,12);
        Label(new Rect(30,234,420,30),"Background opacity",16,Ink,bold:true);
        var opacity=GUI.HorizontalSlider(new Rect(30,278,550,25),Plugin.Opacity.Value,.8f,1f);
        if(Math.Abs(opacity-Plugin.Opacity.Value)>.001f)Plugin.Opacity.Value=opacity;
        Label(new Rect(596,270,92,42),Math.Round(opacity*100)+"%",14,AccentText,bold:true,center:true);
        Surface(new Rect(16,346,688,116),Panel,Edge,12);
        Label(new Rect(30,357,420,32),"Window scale",16,Ink,bold:true);
        float max=Mathf.Min(Screen.width/W,Screen.height/H,1.8f);
        float scale=GUI.HorizontalSlider(new Rect(30,403,550,25),_scale,Mathf.Min(.65f,max),max);
        if(Math.Abs(scale-_scale)>.001f){_scale=scale;ClampWindow();SaveWindow();}
        Label(new Rect(596,394,92,42),Math.Round(_scale*100)+"%",14,AccentText,bold:true,center:true);
        if(Button(new Rect(16,478,220,40),"Reset window")){_x=20;_y=70;_scale=1;ClampWindow();SaveWindow();}
        if(Button(new Rect(244,478,220,40),"Reset shortcut to F8")){Plugin.ToggleKey.Value=KeyCode.F8;_capturingKey=false;}
    }
    private void Inspection()
    {
        var item=_inspect;
        if(item==null)return;
        // Block underlying mouse clicks by drawing the dialog after catalogue;
        // tile handling checks _inspect before starting any drag.
        Rect r=new(104,165,512,336);
        if(Event.current.type==EventType.MouseDown&&!r.Contains(Event.current.mousePosition)){_inspect=null;Event.current.Use();return;}
        Rounded(new Rect(r.x-5,r.y+5,r.width+10,r.height+8),new Color(0,0,0,.42f),15);
        Surface(r,Panel,AccentFill,14);
        Label(new Rect(r.x+18,r.y+10,420,40),"Item inspection",18,Ink,bold:true);
        if(Button(new Rect(r.x+460,r.y+13,36,32),"×",font:19)){_inspect=null;return;}
        Rounded(new Rect(r.x+18,r.y+58,180,145),Inset,9);
        DrawIcon(new Rect(r.x+22,r.y+62,172,137),item);
        Label(new Rect(r.x+212,r.y+58,282,64),item.Name,17,Ink,bold:true,wrap:true,top:true);
        Label(new Rect(r.x+212,r.y+126,282,55),item.CategoryTrail,12,Muted,wrap:true,top:true);
        Label(new Rect(r.x+212,r.y+182,282,25),item.Width+" × "+item.Height+"  •  Stack "+item.StackSize,13,AccentText);
        Label(new Rect(r.x+18,r.y+216,478,25),"Catalogue value: "+Protocol.Number(item.Price)+" ₽",13,Ink);
        Label(new Rect(r.x+18,r.y+246,478,25),item.Assembly!=null?"Saved configuration • "+(item.Assembly.Length-1)+" attached parts":"Template: "+item.Id,11,Muted);
        if(Button(new Rect(r.x+18,r.y+286,230,34),IsFavorite(item)?"Remove favorite":"Add favorite"))Favorite(item);
        if(Button(new Rect(r.x+262,r.y+286,232,34),"Close inspection","primary"))_inspect=null;
    }
}
