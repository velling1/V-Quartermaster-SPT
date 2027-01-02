using System.Text.Json;
using BepInEx.Logging;
using SPTushonka.Common.Http;
using UnityEngine;

namespace Quartermaster.Client;

internal sealed partial class Overlay(ManualLogSource log) : IDisposable
{
    private const float W=864,H=700,BodyW=720,BodyX=144;
    // Graphite / crimson: accents are restrained, with readable light text.
    private static readonly Color Ink=new(.94f,.95f,.96f), Muted=new(.64f,.67f,.72f),
        Accent=new(.86f,.24f,.34f), AccentText=new(1f,.56f,.63f), AccentFill=new(.67f,.13f,.23f),
        Selected=new(.20f,.105f,.14f), Green=new(.43f,.82f,.62f), Red=new(1f,.43f,.49f),
        Panel=new(.078f,.087f,.105f), Card=new(.105f,.118f,.142f),
        Edge=new(.20f,.22f,.26f), Dark=new(.047f,.052f,.066f),
        Inset=new(.062f,.069f,.084f), Control=new(.135f,.15f,.18f);

    private readonly Dictionary<string,GUIStyle> _styles=new();
    private readonly List<Texture2D> _textures=[];
    private readonly Dictionary<Color,Texture2D> _buttonTextures=new();
    private readonly IconCache _icons=new();
    private bool _currencyTab,_fir,_statusGood,_ready,_deliveryUncertain,_restartRequired,_categoriesOpen;
    private string _status="Connecting to local profile…",_query="",_category="",_categoryBrowse="",_amount="1",_currencyAmount="100000",_profile="",_instance="";
    private ItemCard[] _items=[],_results=[];
    private CategoryCard[] _categories=[];
    private ItemCard? _selected,_selectedCurrency,_candidate;
    private int _page,_catPage,_tarcoins;
    private Task<CatalogReply>? _catalogTask;
    private Task<DeliveryReply>? _deliveryTask;
    private DeliveryOrder? _pending;
    private NativeStash.Target? _pendingTarget;
    private bool _dragging,_rotate,_moving,_resizing,_initialized;
    private Vector2 _press,_startWindow;
    private float _x,_y,_scale=1,_startScale;
    internal bool Open {get;private set;}
    private bool Busy=>_catalogTask!=null||_deliveryTask!=null||_characterTask!=null;
    private bool CanOrder=>_ready&&!Busy&&!_deliveryUncertain&&!_restartRequired;
    internal bool Locked=>_pendingTarget!=null&&(_deliveryTask!=null||_deliveryUncertain)&&Open;
    internal Rect PhysicalRect=>new(_x,_y,W*_scale,H*_scale);
    private static Vector2 ScreenMouse=>new(Input.mousePosition.x,Screen.height-Input.mousePosition.y);

    internal void Show()
    {
        if(!_initialized){_x=Plugin.WindowX.Value;_y=Plugin.WindowY.Value;_scale=Plugin.WindowScale.Value;_initialized=true;InitCollections();}
        ClampWindow(); Open=true;
        SelectionCompatibility.Visible=true;SelectionCompatibility.Window=PhysicalRect;NativeFavoriteDrag.ActiveOverlay=this;
        if(!Busy&&!_deliveryUncertain&&!_restartRequired)
        {if(_section==Section.Character)LoadCharacter();else LoadCatalog();}
    }
    private void SaveWindow(){if(!_initialized)return;Plugin.WindowX.Value=_x;Plugin.WindowY.Value=_y;Plugin.WindowScale.Value=_scale;}
    internal void Close()
    {
        if(Open)SaveWindow();
        Open=false;SelectionCompatibility.Visible=false;NativeFavoriteDrag.Clear();EndNativeFavorite();_bulkSending=false;_capturingKey=false;_inspect=null;CancelInteraction();
    }
    internal void CancelInteraction()
    {
        _moving=_resizing=_dragging=_categoriesOpen=false;_candidate=null;_capturingKey=false;_inspect=null;EndNativeFavorite();
    }
    private void ClampWindow()
    {
        float max=Mathf.Min(Screen.width/W,Screen.height/H,1.8f);
        _scale=Mathf.Clamp(_scale,Mathf.Min(.65f,max),max);
        _x=Mathf.Clamp(_x,0,Mathf.Max(0,Screen.width-W*_scale));
        _y=Mathf.Clamp(_y,0,Mathf.Max(0,Screen.height-H*_scale));
    }
    internal void Update()
    {
        if(!Open)return;
        if(!Input.GetMouseButton(0))EndNativeFavorite();
        ClampWindow();SelectionCompatibility.Window=PhysicalRect;
        if(_bulkSending)TickBulk();
        if(_ready&&ItemSection)
        {
            IEnumerable<ItemCard> visible=_currencyTab?_items.Where(x=>x.Currency.Length>0):_results.Skip(_page*4).Take(12);
            if(_inspect!=null)visible=visible.Prepend(_inspect);
            _icons.Tick(visible);
        }
        else if(_ready&&_section==Section.Cart)
            _icons.Tick(_cart.Skip(_listPage).Take(7).Select(ResolveCart).OfType<ItemCard>());
        var mouse=ScreenMouse;
        if(_moving||_resizing)
        {
            if(Input.GetMouseButton(0)){
                if(_moving){_x=_startWindow.x+mouse.x-_press.x;_y=_startWindow.y+mouse.y-_press.y;}
                else _scale=_startScale+Mathf.Max((mouse.x-_press.x)/W,(mouse.y-_press.y)/H);
                ClampWindow();
            }else{_moving=_resizing=false;SaveWindow();}
        }
        SelectionCompatibility.Window=PhysicalRect;
        if(_candidate==null)return;
        if(Input.GetMouseButton(0))
        {
            if((mouse-_press).sqrMagnitude>36)_dragging=true;
            if(_dragging&&Input.GetKeyDown(KeyCode.R))_rotate=!_rotate;
        }
        else
        {
            var item=_candidate;_candidate=null;
            var drop=FavoriteDrop.Target(_dragging,item.Currency.Length==0,OverFavorites(mouse),PhysicalRect.Contains(mouse));
            _dragging=false;
            if(drop==ItemDropTarget.Favorites){AddFavoriteFromDrag(item);return;}
            if(drop!=ItemDropTarget.Stash||!CanOrder)return;
            if(NativeStash.TryTarget(Input.mousePosition,_rotate,out var target,out var error))
                Send(item,item.Currency.Length==0?_amount:_currencyAmount,item.Currency.Length==0&&_fir,target);
            else Status(error);
        }
    }

    private void Status(string message, bool good = false)
    {
        _status = message;
        _statusGood = good;
    }

    private void LoadCatalog()
    {
        if (Busy || _deliveryUncertain || _restartRequired) return;
        _ready = false;
        Status("Loading catalogue from your SPT server…");
        _catalogTask = GetCatalog();
    }

    private static async Task<CatalogReply> GetCatalog()
    {
        var raw = await RequestHandler.GetJsonAsync(Protocol.CatalogPath).ConfigureAwait(false);
        return JsonSerializer.Deserialize<CatalogReply>(raw) ?? throw new InvalidOperationException("Empty catalogue response.");
    }

    private static async Task<DeliveryReply> PostOrder(DeliveryOrder order)
    {
        var raw = await RequestHandler.PostJsonAsync(Protocol.DeliverPath, JsonSerializer.Serialize(order)).ConfigureAwait(false);
        return JsonSerializer.Deserialize<DeliveryReply>(raw) ?? throw new InvalidOperationException("Empty delivery response.");
    }

    internal void Poll()
    {
        PollCharacter();
        if (_catalogTask?.IsCompleted == true)
        {
            var task = _catalogTask;
            _catalogTask = null;
            try
            {
                var response = task.GetAwaiter().GetResult();
                if (!response.Ok || response.Revision != Protocol.Revision || string.IsNullOrEmpty(response.ServerInstance))
                {
                    _ready = false;
                    Status(response.Revision != Protocol.Revision ? "Server and client versions do not match." : response.Message);
                }
                else
                {
                    var previous = _selected?.Id;
                    var previousCurrency = _selectedCurrency?.Currency;
                    _items = response.Items ?? [];
                    _categories = response.Categories ?? [];
                    _tarcoins = response.TarcoinBalance;
                    _profile = response.ProfileName;
                    _instance = response.ServerInstance;
                    _ready = true;
                    _selected = (_section==Section.Favorites?FavoriteCards():_items.AsEnumerable()).FirstOrDefault(x => x.Id == previous);
                    _selectedCurrency = _items.FirstOrDefault(x => x.Currency == previousCurrency)
                        ?? Currency("RUB") ?? Currency("TC");
                    if (_category.Length > 0 && !_categories.Any(c => c.Id == _category)) _category = "";
                    RefreshResults();
                    Status("Use Gear for direct stash delivery, or Messenger from any supported menu.", true);
                }
            }
            catch (Exception ex)
            {
                _ready = false;
                Status("Could not reach Quartermaster's server module. Check installation and SPT server log.");
                log.LogError("Catalog request failed: " + ex);
            }
        }

        if (_deliveryTask?.IsCompleted == true)
        {
            var task = _deliveryTask;
            _deliveryTask = null;
            try
            {
                var reply = task.GetAwaiter().GetResult();
                if (_pending?.RequestId != reply.RequestId) throw new InvalidOperationException("Unexpected delivery receipt.");
                _deliveryUncertain = false;
                if (reply.Ok) _tarcoins = reply.TarcoinBalance;
                if (!reply.Ok && reply.Message.Contains("server restarted", StringComparison.OrdinalIgnoreCase)) { _ready = false; if(_pendingTarget!=null)_restartRequired=true; }
                if(reply.RequiresRestart||_restartRequired){_restartRequired=true;Status(reply.Message+" Restart the game before moving items.");}
                else if(reply.Ok && _pendingTarget!=null)
                {
                    if(NativeStash.Apply(_pendingTarget,reply,out var syncError))Status(reply.Message,true);
                    else{_restartRequired=true;Status(syncError);}
                }
                else Status(reply.Message,reply.Ok);
                TrackReceipt(reply);
                _pending=null;_pendingTarget=null;
            }
            catch (Exception ex)
            {
                log.LogError("Delivery receipt unavailable: " + ex);
                _deliveryUncertain = true;_bulkSending=false;
                Status(_pendingTarget!=null?"No stash receipt. Retry the same request or restart; do not move items.":"No receipt. Check Messenger and balance before retrying.");
            }
        }
    }

    private void Send(ItemCard item, string amount, bool fir, NativeStash.Target? target=null)
    {
        if (!CanOrder) return;
        if(!Protocol.TryAmount(amount,out int n)){Status("Enter a valid quantity first.");return;}
        var error = Protocol.ValidateAmount(item, n, _tarcoins);
        if (error != null) { Status(error); return; }
        if(target!=null&&(item.Currency=="TC"||Protocol.EstimateStacks(item,n)>Protocol.MaxDirectStacks))
        { Status("Direct stash delivery supports at most 20 stacks; use Messenger for larger orders.");return;}
        _pendingTarget=target;
        _pending = new DeliveryOrder
        {
            RequestId = Guid.NewGuid().ToString("N"),
            ServerInstance = _instance,
            ItemId = item.Assembly?[0].Template??item.Id,
            Assembly=item.Assembly,
            Quantity = n,
            FoundInRaid = fir,
            Drop=target?.Order
        };
        Status(target!=null?"Checking stash space and placing items…":"Sending request to your local SPT server…");
        _deliveryTask = PostOrder(_pending);
    }

    private ItemCard? Currency(string code) => _items.FirstOrDefault(i => i.Currency == code);
    private void RefreshResults()
    {
        _results = Protocol.Filter((_section==Section.Favorites?FavoriteCards():_items.AsEnumerable()).Where(i=>i.Currency.Length==0).ToArray(), _category, _query);
        _page = 0;
        if (_selected != null && !_results.Any(i=>i.Id==_selected.Id)) _selected = null;
    }

    internal void Draw()
    {
        var matrix=GUI.matrix;var depth=GUI.depth;var color=GUI.color;var enabled=GUI.enabled;
        var bg=GUI.backgroundColor;var content=GUI.contentColor;
        try
        {
            GUI.depth=-10000;GUI.enabled=true;GUI.color=GUI.backgroundColor=GUI.contentColor=Color.white;
            GUI.matrix=Matrix4x4.TRS(new Vector3(_x,_y,0),Quaternion.identity,new Vector3(_scale,_scale,1));
            // Soft, three-layer shadow: no per-frame texture allocations.
            Rounded(new Rect(-6,-3,W+12,H+14),new Color(0,0,0,.12f),20);
            Rounded(new Rect(-3,0,W+6,H+10),new Color(0,0,0,.18f),18);
            Rounded(new Rect(0,3,W,H+4),new Color(0,0,0,.28f),16);
            Rounded(new Rect(0,0,W,H),new Color(Dark.r,Dark.g,Dark.b,Plugin.Opacity.Value),14);
            Header();Sidebar();
            var shell=GUI.matrix;
            GUI.matrix=shell*Matrix4x4.TRS(new Vector3(BodyX,0,0),Quaternion.identity,Vector3.one);
            Label(new Rect(16,76,688,30),_section==Section.Cart?"Delivery cart":_section==Section.Character?"Character progression":_section.ToString(),21,Ink,bold:true);
            if(Runner.CurrentScreen()==EFT.UI.Screens.EEftScreenType.EditBuild&&
                Button(new Rect(448,76,256,32),"Queue missing build parts","primary",enabled:CanOrder&&!_bulkSending,font:12))
                QueueMissingBuildParts();
            bool dialog=_inspect!=null;
            if(dialog)GUI.enabled=false;
            if(ItemSection)
            {
                if(_currencyTab)Currencies();else Catalogue();
                Detail(_currencyTab?_selectedCurrency:_selected);
            }
            else switch(_section)
            {
                case Section.Character:CharacterPanel();break;
                case Section.Cart:CartPanel();break;
                case Section.Loadouts:LoadoutPanel();break;
                case Section.History:HistoryPanel();break;
                case Section.Settings:SettingsPanel();break;
            }
            GUI.enabled=true;
            Footer();
            if(NativeFavoriteActive&&_section==Section.Favorites&&IsFavoriteDropPoint(ScreenMouse))
                Label(new Rect(294,151,408,22),"Release stash item to save favorite",12,AccentText,bold:true,center:true);
            if(_categoriesOpen&&!_currencyTab&&ItemSection)CategoryPicker();
            if(_inspect!=null)Inspection();
            GUI.matrix=shell;
            var e=Event.current;
            if(e!=null&&e.type==EventType.MouseDown&&e.button==0&&!Locked)
            {
                if(new Rect(W-25,H-25,25,25).Contains(e.mousePosition)){_resizing=true;_startScale=_scale;_press=ScreenMouse;e.Use();}
                else if(new Rect(0,0,555,64).Contains(e.mousePosition)){_moving=true;_press=ScreenMouse;_startWindow=new Vector2(_x,_y);GUI.FocusControl(null);e.Use();}
            }
            if(e!=null&&e.isMouse&&PhysicalRect.Contains(ScreenMouse))e.Use();
            if(_dragging&&_candidate!=null)
            {
                GUI.matrix=Matrix4x4.identity;
                var m=ScreenMouse;var r=new Rect(m.x+12,m.y+12,190,92);
                Surface(r,Panel,Accent,10);
                DrawIcon(new Rect(r.x+5,r.y+4,58,56),_candidate);
                Label(new Rect(r.x+68,r.y+6,115,53),_candidate.ShortName.Length>0?_candidate.ShortName:_candidate.Name,13,Ink,bold:true,wrap:true,top:true);
                string hint=_candidate.Currency.Length==0&&OverFavorites(m)?"Release to save favorite":
                    _candidate.Currency.Length==0?"Favorites or stash • R to turn":_rotate?"Rotated • R to turn":"Drop in stash • R to turn";
                Label(new Rect(r.x+8,r.y+62,174,25),hint,10,AccentText,center:true);
            }
        }
        finally{GUI.matrix=matrix;GUI.depth=depth;GUI.color=color;GUI.enabled=enabled;GUI.backgroundColor=bg;GUI.contentColor=content;}
    }
    private void Header()
    {
        Rounded(new Rect(5,5,W-10,63),Panel,11);
        Rounded(new Rect(15,13,44,44),AccentFill,12);
        Rounded(new Rect(19,15,36,2),Accent,1);
        Label(new Rect(15,13,44,44),"V",28,Ink,bold:true,center:true);
        Label(new Rect(72,10,430,31),"V's Quartermaster",24,Ink,bold:true);
        Label(new Rect(73,40,420,17),_ready?_profile+"  •  Local inventory": "Local inventory",12,Muted);
        var balance=new Rect(565,12,142,46);
        Surface(balance,Inset,Edge,9);
        Label(new Rect(575,14,30,40),"TC",11,AccentText,bold:true);
        Label(new Rect(607,13,90,42),_ready?Protocol.Number(_tarcoins):"—",16,Ink,bold:true,center:true);
        if(Button(new Rect(715,17,86,36),"Refresh",enabled:!Busy&&!_deliveryUncertain&&!_restartRequired,font:12))
        {if(_section==Section.Character)LoadCharacter();else LoadCatalog();}
        if(Button(new Rect(809,17,40,36),"×",enabled:!Locked,font:19))Close();
        Rounded(new Rect(17,66,W-34,2),AccentFill,1);
    }
    private string NameOf(string id){var name=_categories.FirstOrDefault(x=>x.Id==id)?.Name;return string.IsNullOrWhiteSpace(name)?"Other items":name;}
    private string CategoryName=>_category.Length==0?"All categories":NameOf(_category);
    private string ParentOf(string id)=>_categories.FirstOrDefault(x=>x.Id==id)?.ParentId??"";
    private bool HasChildren(string id)=>_categories.Any(c=>c.ParentId==id);
    private void ChooseCategory(string id){_category=id;RefreshResults();}
    private void Catalogue()
    {
        var q=Field(new Rect(16,112,398,35),_query,"Search items…");
        if(q!=_query){_query=q;RefreshResults();}
        if(Button(new Rect(422,112,282,35),CategoryName+"  ▾",enabled:_ready,font:13))
        {
            _categoriesOpen=!_categoriesOpen;_catPage=0;
            _categoryBrowse=HasChildren(_category)?_category:ParentOf(_category);
        }
        var breadcrumb=_category.Length==0?"All items":CategoryName;
        if(_category.Length>0&&ParentOf(_category).Length>0)breadcrumb=NameOf(ParentOf(_category))+" / "+CategoryName;
        Label(new Rect(16,151,500,22),_ready?(_section==Section.Favorites?"Favorites / "+breadcrumb:breadcrumb):"Catalogue",12,Ink,bold:true);
        if(_ready)Label(new Rect(526,151,178,22),Protocol.Number(_results.Length)+" items",12,Muted,center:true);
        if(!_ready){Empty(new Rect(16,177,688,354),"Catalogue unavailable","Start SPT with both Quartermaster modules installed.");return;}
        if(_results.Length==0){Empty(new Rect(16,177,688,354),"No matching items",_section==Section.Favorites?"Drag from Catalogue or your game stash onto Favorites.":"Try a different search.");return;}
        const int per=12;
        int last=Math.Max(0,(_results.Length+3)/4-3);_page=Math.Clamp(_page,0,last);
        var e=Event.current;
        if(_inspect==null&&!_categoriesOpen&&e.type==EventType.ScrollWheel&&new Rect(16,177,688,308).Contains(e.mousePosition))
        {_page=Math.Clamp(_page+Math.Sign(e.delta.y),0,last);e.Use();}
        for(int i=0;i<per;i++)
        {
            int idx=_page*4+i;if(idx>=_results.Length)break;
            Tile(new Rect(16+(i%4)*173,177+(i/4)*104,169,100),_results[idx],false);
        }
        if(Button(new Rect(246,494,40,33),"‹",enabled:_page>0,font:22))_page=Math.Max(0,_page-3);
        Label(new Rect(292,494,136,33),(_page*4+1)+"–"+Math.Min(_results.Length,_page*4+12)+" / "+_results.Length,12,Muted,center:true);
        if(Button(new Rect(434,494,40,33),"›",enabled:_page<last,font:22))_page=Math.Min(last,_page+3);
    }
    private void CategoryPicker()
    {
        var panel=new Rect(372,148,332,340);
        if(Event.current.type==EventType.MouseDown&&!panel.Contains(Event.current.mousePosition)
            &&!new Rect(422,112,282,35).Contains(Event.current.mousePosition))
        {_categoriesOpen=false;return;}
        Rounded(new Rect(panel.x+3,panel.y+5,panel.width,panel.height),new Color(0,0,0,.42f),12);
        Surface(panel,Panel,Edge,11);
        Rounded(new Rect(panel.x+12,panel.y+4,panel.width-24,2),Accent,1);
        if(_categoryBrowse.Length>0)
        {
            if(Button(new Rect(380,154,42,30),"‹",font:20))
            {_categoryBrowse=ParentOf(_categoryBrowse);_catPage=0;}
            Label(new Rect(430,154,266,30),NameOf(_categoryBrowse),14,Ink,bold:true);
        }
        else Label(new Rect(384,154,310,30),"Browse categories",14,Ink,bold:true);
        string allLabel=_categoryBrowse.Length==0?"All categories":"All "+NameOf(_categoryBrowse);
        if(Button(new Rect(380,189,316,32),allLabel,_category==_categoryBrowse?"rowOn":"row",font:13))
        {ChooseCategory(_categoryBrowse);_categoriesOpen=false;return;}
        var children=_categories.Where(c=>c.ParentId==_categoryBrowse).ToArray();
        const int rows=6;int pages=Math.Max(1,(children.Length+rows-1)/rows);_catPage=Math.Clamp(_catPage,0,pages-1);
        for(int i=0;i<rows;i++)
        {
            int idx=_catPage*rows+i;if(idx>=children.Length)break;
            var cat=children[idx];bool group=HasChildren(cat.Id);
            var r=new Rect(380,226+35*i,316,32);
            if(Button(r,"",cat.Id==_category?"rowOn":"row"))
            {
                ChooseCategory(cat.Id);
                if(group){_categoryBrowse=cat.Id;_catPage=0;}
                else _categoriesOpen=false;
                return;
            }
            Label(new Rect(r.x+10,r.y,235,r.height),cat.Name,13,Ink);
            Label(new Rect(r.x+242,r.y,48,r.height),Protocol.Number(cat.Count),11,Muted,center:true);
            if(group)Label(new Rect(r.x+290,r.y,20,r.height),"›",18,AccentText,center:true);
        }
        Pager(380,446,316,_catPage,pages,p=>_catPage=p);
    }
    private void Tile(Rect r,ItemCard item,bool currency)
    {
        bool selected=(currency?_selectedCurrency:_selected)?.Id==item.Id;
        bool hover=r.Contains(Event.current.mousePosition)&&!_categoriesOpen&&_inspect==null;
        Surface(r,selected?Selected:hover?Control:Card,selected?Accent:hover?AccentText:Edge,9);
        float iconH=r.height-42;
        var imageArea=new Rect(r.x+5,r.y+5,r.width-10,iconH);
        Rounded(imageArea,Inset,6);
        if(selected)Rounded(new Rect(r.x+3,r.y+10,3,r.height-20),Accent,1.5f);
        if(!currency&&_inspect==null&&!_categoriesOpen)
        {
            var star=new Rect(r.x+r.width-27,r.y+5,22,22);
            if(hover&&Event.current.type==EventType.MouseDown&&Event.current.button==0&&star.Contains(Event.current.mousePosition))
            {Favorite(item);Event.current.Use();return;}
        }
        if(hover&&Event.current.type==EventType.MouseDown&&!Locked&&(Event.current.button==0||Event.current.button==1))
        {
            if(currency){if(_selectedCurrency?.Id!=item.Id)_currencyAmount=DefaultAmount(item.Currency).ToString();_selectedCurrency=item;}
            else{if(_selected?.Id!=item.Id)_amount="1";_selected=item;}
            GUI.FocusControl(null);
            if(Event.current.button==1){_inspect=item;_candidate=null;}
            else if(item.Currency!="TC"&&(CanOrder||item.Currency.Length==0&&_ready)){_candidate=item;_press=ScreenMouse;_rotate=false;}
            Event.current.Use();
        }
        DrawIcon(new Rect(imageArea.x+4,imageArea.y+2,imageArea.width-8,imageArea.height-4),item);
        if(item.IsPreset)
        {
            Rounded(new Rect(r.x+8,r.y+8,49,15),Selected,4);
            Label(new Rect(r.x+8,r.y+8,49,15),item.Assembly!=null?"BUILD":"PRESET",9,AccentText,bold:true,center:true);
        }
        else if(item.StackSize>1&&item.Currency!="TC")
        {
            Rounded(new Rect(r.x+8,r.y+8,54,15),Panel,4);
            Label(new Rect(r.x+10,r.y+8,50,15),"×"+item.StackSize,10,Muted);
        }
        if(!currency)
        {
            var star=new Rect(r.x+r.width-27,r.y+5,22,22);
            Rounded(star,IsFavorite(item)?Selected:Inset,5);
            Label(star,IsFavorite(item)?"★":"☆",17,IsFavorite(item)?AccentText:Muted,center:true);
        }
        Label(new Rect(r.x+8,r.y+iconH+9,r.width-16,32),item.Name,12,Ink,bold:selected,wrap:true,top:true);
    }
    private void DrawIcon(Rect r,ItemCard card)
    {
        if(Event.current.type!=EventType.Repaint)return;
        try
        {
            var sprite=_icons.Get(card);
            if(sprite!=null&&sprite.texture!=null)
            {
                var t=sprite.texture;var sr=sprite.textureRect;
                float scale=Mathf.Min(r.width/sr.width,r.height/sr.height);
                if(scale>0&&float.IsFinite(scale))
                {
                    var dest=new Rect(r.center.x-sr.width*scale*.5f,r.center.y-sr.height*scale*.5f,sr.width*scale,sr.height*scale);
                    GUI.DrawTextureWithTexCoords(dest,t,new Rect(sr.x/t.width,sr.y/t.height,sr.width/t.width,sr.height/t.height),true);return;
                }
            }
        }catch{}
        Label(r,card.Currency.Length>0?card.Currency:_icons.Status(card),12,Muted,center:true,wrap:true);
    }
    private static int DefaultAmount(string code)=>code switch{"RUB"=>100000,"TC"=>100,_=>1000};
    private static int[] Presets(string code)=>code switch{"RUB"=>[100000,500000,1000000],"TC"=>[100,500,1000],_=>[1000,5000,10000]};
    private static string ShortNumber(int n)=>n>=1000000?$"{n/1000000:0}M":n>=1000?$"{n/1000:0}K":n.ToString();
    private void Currencies()
    {
        string[] codes=["RUB","USD","EUR","TC"];
        for(int i=0;i<4;i++)
        {
            var item=Currency(codes[i]);float x=16+(i%2)*348,y=115+(i/2)*206;
            Surface(new Rect(x,y,340,198),Panel,Edge,10);
            if(item==null){Label(new Rect(x,y,340,150),codes[i]+" unavailable",15,Muted,center:true);continue;}
            Tile(new Rect(x+8,y+8,324,113),item,true);
            Label(new Rect(x+12,y+126,316,22),item.Currency=="TC"?"Balance: "+Protocol.Number(_tarcoins):"Drag to stash or send to Messenger",12,Muted,center:true);
            var amounts=Presets(codes[i]);
            for(int k=0;k<amounts.Length;k++)
                if(Button(new Rect(x+8+k*110,y+155,104,34),ShortNumber(amounts[k]),enabled:CanOrder))
                {_selectedCurrency=item;_currencyAmount=amounts[k].ToString();}
        }
    }
    private void Detail(ItemCard? item)
    {
        Surface(new Rect(16,537,688,101),Panel,Edge,10);
        if(item!=null)Rounded(new Rect(19,548,3,79),AccentFill,1.5f);
        if(item==null){Label(new Rect(28,547,664,78),"Select an item or drag its card into your stash.",16,Muted,center:true);return;}
        bool currency=item.Currency.Length>0,tc=item.Currency=="TC";
        var amount=currency?_currencyAmount:_amount;
        Label(new Rect(28,542,410,28),item.Name,15,Ink,bold:true);
        Label(new Rect(446,542,246,28),tc?"Credits balance":item.Assembly!=null?(item.Assembly.Length-1)+" attached parts":item.IsPreset?"Default preset":$"{item.Width} × {item.Height}   /   Stack {item.StackSize}",11,AccentText,center:true);
        int step=currency?DefaultAmount(item.Currency):1;
        if(Button(new Rect(28,576,31,34),"−",enabled:CanOrder,font:18))amount=Math.Max(1,(Protocol.TryAmount(amount,out var n)?n:1)-step).ToString();
        amount=Field(new Rect(64,576,98,34),amount,"Qty",true,CanOrder);
        if(Button(new Rect(167,576,31,34),"+",enabled:CanOrder,font:18))amount=Math.Min(Protocol.MaxQuantity,(Protocol.TryAmount(amount,out var n)?n:0)+step).ToString();
        if(currency)_currencyAmount=amount;else _amount=amount;
        bool valid=Protocol.TryAmount(amount,out var qty);string? validation=valid?Protocol.ValidateAmount(item,qty,_tarcoins):"Enter a valid quantity.";
        if(!currency){var old=GUI.enabled;GUI.enabled=CanOrder;_fir=GUI.Toggle(new Rect(205,576,127,34),_fir," Found in raid",Style("toggle",11));GUI.enabled=old;}
        if(!tc&&Button(new Rect(337,576,150,34),"Auto-place","primary",enabled:CanOrder&&Runner.CurrentScreen()==EFT.UI.Screens.EEftScreenType.Inventory&&!Runner.IsHideout()&&validation==null&&Protocol.EstimateStacks(item,qty)<=Protocol.MaxDirectStacks,font:13))
        {
            if(NativeStash.TryCurrent(out var target,out var error))Send(item,amount,!currency&&_fir,target);
            else Status(error);
        }
        if(Button(new Rect(tc?337:494,576,tc?355:198,34),tc?"Add TarCoins":"Send to Messenger",tc?"primary":"button",enabled:CanOrder&&validation==null,font:13))
            Send(item,amount,!currency&&_fir);
        Label(new Rect(28,614,tc?664:480,18),validation??(tc?"TarCoins are a balance, not a physical stash item.":$"{Protocol.Number((double)Protocol.EstimateStacks(item,qty))} stack(s)  •  Right-click to inspect"),11,validation!=null?Red:Muted);
        if(!tc&&Button(new Rect(558,612,134,24),"+ Add to cart",enabled:CanOrder&&validation==null&&!_bulkSending,font:11))
            AddCart(item,amount,!currency&&_fir);
    }
    private void Footer()
    {
        Rounded(new Rect(5,646,BodyW-10,49),Panel,10);RectFill(new Rect(16,645,BodyW-32,1),Edge);
        Rounded(new Rect(16,665,7,7),Busy?AccentText:_statusGood?Green:Red,3.5f);
        Label(new Rect(31,650,_deliveryUncertain?402:645,43),_status,12,Busy?AccentText:_statusGood?Green:Ink,wrap:true);
        if(_deliveryUncertain)
        {
            if(Button(new Rect(437,656,126,35),"Retry same order",enabled:!Busy,font:11)&&_pending!=null)
            {Status("Checking the same delivery request…");_deliveryTask=PostOrder(_pending);}
            if(Button(new Rect(568,656,126,35),_pendingTarget!=null?"Restart required":"Clear pending",enabled:!Busy,font:11))
            {
                if(_pendingTarget!=null){_restartRequired=true;Status("Restart the game before moving items. Delivery may already be saved.");}
                else Status("Pending receipt cleared. Verify delivery before sending again.");
                _pending=null;_pendingTarget=null;_pendingLine=null;_bulkSending=false;_deliveryUncertain=false;
            }
        }
        // The small diagonal corner grip is the resize handle.
        for(int i=0;i<3;i++)
        {
            int length=4+4*i;
            RectFill(new Rect(BodyW-3-length,H-3,length,1),Muted);
            RectFill(new Rect(BodyW-3,H-3-length,1,length),Muted);
        }
    }

    private void Empty(Rect rect,string headline,string message)
    {
        Rounded(rect,Card,10);
        Label(new Rect(rect.x+16,rect.y+rect.height*.40f-20,rect.width-32,30),headline,17,Ink,center:true,bold:true);
        Label(new Rect(rect.x+22,rect.y+rect.height*.40f+15,rect.width-44,100),message,13,Muted,center:true,wrap:true,top:true);
    }

    private void Pager(float x,float y,float width,int page,int total,Action<int> change)
    {
        float inner=Mathf.Min(width,208), left=x+(width-inner)*.5f;
        if (Button(new Rect(left,y,38,33),"‹",enabled:page>0,font:22)) change(page-1);
        Label(new Rect(left+44,y,inner-88,33),$"{page+1} / {total}",12,Muted,center:true);
        if (Button(new Rect(left+inner-38,y,38,33),"›",enabled:page+1<total,font:22)) change(page+1);
    }

    private static void RectFill(Rect rect,Color color)
    {
        var previous=GUI.color;
        GUI.color=color;
        GUI.DrawTexture(rect,Texture2D.whiteTexture);
        GUI.color=previous;
    }

    private static void Rounded(Rect r,Color color,float radius)
    {
        if(Event.current.type!=EventType.Repaint)return;
        GUI.DrawTexture(r,Texture2D.whiteTexture,ScaleMode.StretchToFill,true,0,color,0,radius);
    }
    private static void Surface(Rect r,Color fill,Color edge,float radius)
    {
        Rounded(r,edge,radius);
        Rounded(new Rect(r.x+1,r.y+1,r.width-2,r.height-2),fill,Mathf.Max(0,radius-1));
    }

    private GUIStyle Style(string kind,int font=14,Color? color=null,bool bold=false,bool center=false,bool wrap=false,bool top=false)
    {
        var c=color??Ink;
        string key=$"{kind}:{font}:{c.r}:{c.g}:{c.b}:{c.a}:{bold}:{center}:{wrap}:{top}";
        if (_styles.TryGetValue(key,out var existing)) return existing;
        var s=new GUIStyle(kind switch
        {
            "label"=>GUI.skin.label, "field"=>GUI.skin.textField, "toggle"=>GUI.skin.toggle, _=>GUI.skin.button
        });
        s.fontSize=font;
        s.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
        s.alignment=center?(top?TextAnchor.UpperCenter:TextAnchor.MiddleCenter):(top?TextAnchor.UpperLeft:TextAnchor.MiddleLeft);
        s.wordWrap=wrap;
        s.clipping=TextClipping.Clip;
        s.padding=new RectOffset(kind=="label"?0:12,kind=="label"?0:12,0,0);
        s.margin=new RectOffset(0,0,0,0);
        s.normal.textColor=c;
        s.hover.textColor=c;
        s.active.textColor=c;
        s.focused.textColor=c;
        if (kind!="label" && kind!="toggle")
        {
            Color baseColor=kind switch
            {
                "primary"=>AccentFill,"field"=>Inset,"rowOn" or "currencyOn"=>Selected,
                "tabOn"=>Selected,"tab"=>Panel,"row"=>Card,"currency"=>Card,
                _=>Control
            };
            Color hoverColor=kind=="primary"?Color.Lerp(AccentFill,Accent,.55f):Color.Lerp(baseColor,Accent,.12f);
            s.normal.background=Texture(baseColor);
            s.hover.background=Texture(hoverColor);
            s.active.background=Texture(Color.Lerp(baseColor,Accent,.25f));
            s.focused.background=Texture(hoverColor);
            s.border=new RectOffset(8,8,8,8);
            if(kind=="primary")
            {
                s.normal.textColor=Ink; s.hover.textColor=Ink; s.active.textColor=Ink; s.focused.textColor=Ink;
            }
        }
        _styles[key]=s;
        return s;
    }

    private Texture2D Texture(Color color)
    {
        if(_buttonTextures.TryGetValue(color,out var cached)&&cached!=null)return cached;
        // Cached anti-aliased nine-slice background. The radius stays constant
        // for different button widths; no texture generation during repaint
        // once a color has been seen.
        const int size=19,radius=7;
        var texture=new Texture2D(size,size,TextureFormat.RGBA32,false);
        texture.hideFlags=HideFlags.HideAndDontSave;
        texture.wrapMode=TextureWrapMode.Clamp;
        texture.filterMode=FilterMode.Bilinear;
        for(int y=0;y<size;y++)for(int x=0;x<size;x++)
        {
            float dx=Mathf.Max(Mathf.Abs(x-(size-1)*.5f)-(size*.5f-radius),0);
            float dy=Mathf.Max(Mathf.Abs(y-(size-1)*.5f)-(size*.5f-radius),0);
            float alpha=Mathf.Clamp01(radius+.5f-Mathf.Sqrt(dx*dx+dy*dy));
            texture.SetPixel(x,y,new Color(color.r,color.g,color.b,color.a*alpha));
        }
        texture.Apply();
        _textures.Add(texture);_buttonTextures[color]=texture;
        return texture;
    }

    private void Label(Rect rect,string text,int font,Color color,bool bold=false,bool center=false,bool wrap=false,bool top=false)
        => GUI.Label(rect,text,Style("label",font,color,bold,center,wrap,top));

    private bool Button(Rect rect,string text,string kind="button",bool enabled=true,int font=13)
    {
        var was=GUI.enabled;
        GUI.enabled=was&&enabled;
        try
        {
            var clicked=GUI.Button(rect,text,Style(kind,font,kind=="tabOn"?AccentText:Ink,
                bold:kind=="primary"||kind=="tabOn",center:kind!="row"&&kind!="rowOn"));
            // The rounded nine-slice already supplies the background. Draw
            // only a restrained accent on selected/primary controls.
            if(kind=="primary"&&enabled)
                Rounded(new Rect(rect.x+9,rect.y+rect.height-3,rect.width-18,2),Accent,1);
            return clicked;
        }
        finally { GUI.enabled=was; }
    }

    private string Field(Rect rect,string value,string hint,bool integer=false,bool enabled=true,string? controlId=null)
    {
        var was=GUI.enabled;
        GUI.enabled=was&&enabled;
        try
        {
            string control=controlId??(integer?"qm-quantity":"qm-search");
            GUI.SetNextControlName(control);
            var next=GUI.TextField(rect,value,integer?10:80,Style("field",15,Ink,center:integer));
            if(GUI.GetNameOfFocusedControl()==control)
                Rounded(new Rect(rect.x+8,rect.y+rect.height-3,rect.width-16,2),Accent,1);
            if (next.Length==0) Label(new Rect(rect.x+12,rect.y,rect.width-24,rect.height),hint,13,Muted,center:integer);
            return integer ? new string(next.Where(c=>c is >= '0' and <= '9').ToArray()) : next;
        }
        finally { GUI.enabled=was; }
    }

    // Rebuild UI-only resources without losing an order/receipt in flight.
    internal void ResetVisuals()
    {
        foreach (var t in _textures) if (t!=null) UnityEngine.Object.Destroy(t);
        _textures.Clear();
        _styles.Clear();_buttonTextures.Clear();
        _icons.Clear();
    }

    public void Dispose(){SelectionCompatibility.Visible=false;NativeFavoriteDrag.Clear();EndNativeFavorite();ResetVisuals();}
}
