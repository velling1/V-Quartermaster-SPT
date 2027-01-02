using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Comfort.Common;
using EFT;
using EFT.UI.Screens;
using Il2CppInterop.Runtime.Attributes;
using SPTushonka.Common.Http;
using SPTushonka.Reflection.Il2Cpp;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace Quartermaster.Client;

[BepInPlugin("com.mikkel.quartermaster", "velling-Quartermaster", "0.4.4")]
[BepInDependency("com.sptushonka.core", BepInDependency.DependencyFlags.HardDependency)]
[BepInProcess("EscapeFromTarkov.exe")]
public sealed class Plugin : BasePlugin
{
    internal static ManualLogSource Logger=null!;
    internal static ConfigEntry<KeyCode> ToggleKey=null!;
    internal static ConfigEntry<float> WindowX=null!,WindowY=null!,WindowScale=null!,Opacity=null!;
    internal static ConfigEntry<string> Favorites=null!,Loadouts=null!,AssemblyFavorites=null!;
    private Runner? _runner;
    private readonly List<ModulePatch> _patches=[];
    public override void Load()
    {
        Logger=Log;
        ToggleKey=Config.Bind("General","MenuKey",KeyCode.F8,"Open or close V's Quartermaster in offline menus and the hideout.");
        WindowX=Config.Bind("Window","X",20f,"Floating window horizontal position (pixels).");
        WindowY=Config.Bind("Window","Y",70f,"Floating window vertical position (pixels).");
        WindowScale=Config.Bind("Window","Scale",1f,"Floating window size.");
        Opacity=Config.Bind("Window","Opacity",1f,new ConfigDescription("Window opacity",new AcceptableValueRange<float>(.8f,1f)));
        Favorites=Config.Bind("Catalogue","Favorites","","Saved favorite template IDs.");
        AssemblyFavorites=Config.Bind("Catalogue","AssemblyFavorites","[]","Saved equipment and weapon attachment layouts.");
        Loadouts=Config.Bind("Catalogue","Loadouts","","Saved delivery lists.");
        foreach(var patch in new ModulePatch[]{new CaptureUpdaterCtor(),new CaptureUpdaterActivity(),new ObserveNativeIcons(),new NativeFavoriteBeginPatch(),new NativeFavoriteEndPatch(),new NativeFavoriteProcessPatch()})
        {
            try{patch.Enable();_patches.Add(patch);if(patch is NativeFavoriteProcessPatch)NativeFavoriteDrag.ProcessReady=true;}
            catch(Exception e){Log.LogWarning("Optional native stash hook unavailable: "+e.Message);}
        }
        Il2CppInjection.RegisterAll(typeof(Plugin).Assembly,Log);
        _runner=AddComponent<Runner>();
        Log.LogInfo("V's Quartermaster 0.4.4 ready. Open with "+ToggleKey.Value+" in offline menus and the hideout.");
    }
    public override bool Unload()
    {
        if(_runner!=null)UnityEngine.Object.Destroy(_runner);
        foreach(var p in _patches)try{p.Disable();}catch{}
        NativeStash.Clear();
        IconRecovery.Clear();
        SelectionCompatibility.Dispose();NativeFavoriteDrag.Clear();
        return true;
    }
}

public sealed class Runner(IntPtr pointer):MonoBehaviour(pointer)
{
    private Overlay? _overlay;
    private PointerShield? _shield;
    private bool _retryOnHotkey;
    private float _nextErrorLog;
    [HideFromIl2Cpp]
    internal static bool IsOfflineLocal()=>Uri.TryCreate(RequestHandler.Host,UriKind.Absolute,out var host)&&host.IsLoopback&&!string.IsNullOrWhiteSpace(RequestHandler.SessionId);

    // The hideout has its own running AbstractGame and GameWorld. IL2CPP
    // returns base-class wrappers, so use TryCast rather than CLR 'is'.
    [HideFromIl2Cpp]
    internal static EEftScreenType CurrentScreen()
    {
        try{return EftScreenManager.Instance?.CurrentScreenController?.ScreenType??EEftScreenType.None;}
        catch{return EEftScreenType.None;}
    }

    [HideFromIl2Cpp]
    internal static bool IsHideout()
    {
        try
        {
            var screen=CurrentScreen();
            if(screen is EEftScreenType.Hideout or EEftScreenType.HideoutAreaItemsTransfer
                or EEftScreenType.HideoutAreaMannequinEquipment or EEftScreenType.HideoutCircleOfCultists)return true;
            if(screen is EEftScreenType.MainMenu or EEftScreenType.Traders or EEftScreenType.Trader
                or EEftScreenType.TraderDialog or EEftScreenType.FleaMarket or EEftScreenType.HealthTreatment)return false;
            if(screen==EEftScreenType.Inventory)
                return EftScreenManager.Instance.RootScreenType==EEftScreenType.Hideout;
            var game=Singleton<AbstractGame>.Instantiated?Singleton<AbstractGame>.Instance:null;
            var world=Singleton<GameWorld>.Instantiated?Singleton<GameWorld>.Instance:null;
            return (game!=null&&game.TryCast<HideoutGame>()!=null)
                ||(world!=null&&world.TryCast<HideoutGameWorld>()!=null);
        }
        catch{return false;}
    }

    [HideFromIl2Cpp]
    internal static bool IsRaidActive()
    {
        try
        {
            var screen=CurrentScreen();
            var game=Singleton<AbstractGame>.Instantiated?Singleton<AbstractGame>.Instance:null;
            var world=Singleton<GameWorld>.Instantiated?Singleton<GameWorld>.Instance:null;
            bool hideoutGame=game!=null&&game.TryCast<HideoutGame>()!=null;
            bool hideoutWorld=world!=null&&world.TryCast<HideoutGameWorld>()!=null;
            bool liveRaidWorld=world!=null&&!hideoutWorld&&world.MainPlayer!=null;
            bool runningRaid=game!=null&&!hideoutGame&&game.Status!=GameStatus.Stopped;
            // Do not mistake the hideout for a raid. A stale non-stopped
            // game without a live raid world may be ignored ONLY in a
            // confirmed frontend screen, never during loading or battle UI.
            bool frontend=screen is EEftScreenType.MainMenu or EEftScreenType.Traders
                or EEftScreenType.Trader or EEftScreenType.TraderDialog
                or EEftScreenType.HealthTreatment or EEftScreenType.FleaMarket
                or EEftScreenType.EditBuild or EEftScreenType.WeaponModding
                or EEftScreenType.Hideout or EEftScreenType.HideoutAreaItemsTransfer
                or EEftScreenType.HideoutAreaMannequinEquipment or EEftScreenType.HideoutCircleOfCultists;
            if(screen==EEftScreenType.Inventory)
                frontend=EftScreenManager.Instance.RootScreenType is EEftScreenType.MainMenu or EEftScreenType.Hideout or EEftScreenType.Inventory
                    or EEftScreenType.Trader or EEftScreenType.Traders;
            bool battle=screen is EEftScreenType.BattleUI or EEftScreenType.TransferItemsInRaid
                or EEftScreenType.Spectator or EEftScreenType.Reconnect;
            return MenuAccess.Block(battle,liveRaidWorld,runningRaid,frontend,
                game!=null&&game.Status==GameStatus.Stopped);
        }
        catch{return true;}
    }

    private EEftScreenType _lastScreen=EEftScreenType.None;
    private bool _forcedCursor;
    private CursorLockMode _previousLock;
    private bool _previousVisible;
    [HideFromIl2Cpp]
    private void RestoreCursor()
    {
        if(!_forcedCursor)return;
        _forcedCursor=false;
        if(IsHideout()&&CurrentScreen()==_lastScreen)
        {Cursor.lockState=_previousLock;Cursor.visible=_previousVisible;}
    }
    public void LateUpdate()
    {
        try
        {
            if(_overlay?.Open==true&&IsOfflineLocal()&&IsHideout()&&!IsRaidActive())
            {
                if(!_forcedCursor&&(!Cursor.visible||Cursor.lockState!=CursorLockMode.None))
                {
                    _previousLock=Cursor.lockState;_previousVisible=Cursor.visible;_forcedCursor=true;
                }
                if(_forcedCursor){Cursor.lockState=CursorLockMode.None;Cursor.visible=true;}
            }
            else RestoreCursor();
        }
        catch(Exception ex){Plugin.Logger.LogDebug("Hideout cursor: "+ex.Message);}
    }

    [HideFromIl2Cpp]
    private void FailUi(Exception ex)
    {
        _retryOnHotkey=true;
        try{_overlay?.Close();RestoreCursor();}catch{}
        try{_shield?.Hide();_shield?.Dispose();}catch{}
        _shield=null;
        if(Time.unscaledTime>=_nextErrorLog)
        {
            _nextErrorLog=Time.unscaledTime+3f;
            Plugin.Logger.LogError("Quartermaster UI interrupted. Press the menu key again to retry: "+ex);
        }
    }

    public void Update()
    {
        try
        {
            bool toggle=Input.GetKeyDown(Plugin.ToggleKey.Value);
            _overlay??=new Overlay(Plugin.Logger);
            // Continue polling a pending delivery even when a screen transition
            // closes the overlay; never discard an ambiguous stash receipt.
            _overlay.Poll();
            var screen=CurrentScreen();
            if(screen!=_lastScreen)
            {
                // Screen changes invalidate Unity GUI resources and pointer
                // surfaces without discarding server receipts or selection.
                RestoreCursor();
                _lastScreen=screen;
                _overlay.CancelInteraction();
                _shield?.Hide();_shield?.Dispose();_shield=null;
                _overlay.ResetVisuals();
                _retryOnHotkey=false;
            }
            bool local=IsOfflineLocal(), raid=IsRaidActive();
            if(raid||!local)
            {
                _overlay.Close();_shield?.Hide();RestoreCursor();
                if(toggle)Plugin.Logger.LogInfo("Quartermaster key ignored: screen="+screen+", active raid="+raid+", local session="+local);
                return;
            }
            if(toggle&&!_overlay.Locked&&!_overlay.CapturingKey)
            {
                if(_retryOnHotkey)
                {
                    _overlay.ResetVisuals();
                    _shield?.Hide();_shield?.Dispose();_shield=null;
                    _retryOnHotkey=false;
                    Plugin.Logger.LogInfo("Reinitializing Quartermaster UI after a screen transition or error.");
                }
                if(_overlay.Open){_overlay.Close();RestoreCursor();}
                // Gear/clinic transitions can leave Cursor.visible or lockState
                // stale. The active raid and local session checks above are the
                // safety boundary, not the cursor's cosmetic state.
                else {_overlay.Show();SelectionCompatibility.Install();Plugin.Logger.LogInfo("Quartermaster opened: "+screen); }
            }
            if(_retryOnHotkey)return;
            IconRecovery.Tick();
            _overlay.Update();
            if(_overlay.Open)
            {
                _shield??=new PointerShield();
                _shield.Show(_overlay.PhysicalRect,_overlay.Locked);
            }
            else _shield?.Hide();
        }
        catch(Exception ex){FailUi(ex);}
    }
    public void OnGUI()
    {
        if(_retryOnHotkey||_overlay?.Open!=true)return;
        try{_overlay.Draw();}
        catch(Exception ex){FailUi(ex);}
    }
    public void OnDestroy(){RestoreCursor();_shield?.Dispose();_overlay?.Dispose();}
}
