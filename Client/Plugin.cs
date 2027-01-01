using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Comfort.Common;
using EFT;
using Il2CppInterop.Runtime.Attributes;
using SPTushonka.Common.Http;
using SPTushonka.Reflection.Il2Cpp;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace Quartermaster.Client;

[BepInPlugin("com.mikkel.quartermaster.client", "V's Quartermaster", "0.3.2")]
[BepInDependency("com.sptushonka.core", BepInDependency.DependencyFlags.HardDependency)]
[BepInProcess("EscapeFromTarkov.exe")]
public sealed class Plugin : BasePlugin
{
    internal static ManualLogSource Logger=null!;
    internal static ConfigEntry<KeyCode> ToggleKey=null!;
    internal static ConfigEntry<float> WindowX=null!,WindowY=null!,WindowScale=null!;
    private Runner? _runner;
    private readonly List<ModulePatch> _patches=[];
    public override void Load()
    {
        Logger=Log;
        ToggleKey=Config.Bind("General","MenuKey",KeyCode.F8,"Open or close V's Quartermaster from the offline main menu.");
        WindowX=Config.Bind("Window","X",20f,"Floating window horizontal position (pixels).");
        WindowY=Config.Bind("Window","Y",70f,"Floating window vertical position (pixels).");
        WindowScale=Config.Bind("Window","Scale",1f,"Floating window size.");
        foreach(var patch in new ModulePatch[]{new CaptureUpdaterCtor(),new CaptureUpdaterActivity(),new ObserveNativeIcons()})
        {
            try{patch.Enable();_patches.Add(patch);}
            catch(Exception e){Log.LogWarning("Optional native stash hook unavailable: "+e.Message);}
        }
        Il2CppInjection.RegisterAll(typeof(Plugin).Assembly,Log);
        _runner=AddComponent<Runner>();
        Log.LogInfo("V's Quartermaster 0.3.2 ready. Open with "+ToggleKey.Value+" in your offline Gear menu.");
    }
    public override bool Unload()
    {
        if(_runner!=null)UnityEngine.Object.Destroy(_runner);
        foreach(var p in _patches)try{p.Disable();}catch{}
        NativeStash.Clear();
        IconRecovery.Clear();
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

    // A previous raid's GameWorld can outlive the raid in post-raid clinic/menu
    // transitions. Prefer the actual game lifecycle state; still block loading,
    // running, and stopping raids. If the lifecycle is unavailable, fail closed
    // while a live player world exists.
    [HideFromIl2Cpp]
    internal static bool IsRaidActive()
    {
        try
        {
            if(Singleton<AbstractGame>.Instantiated&&Singleton<AbstractGame>.Instance is {} game&&game!=null)
                return game.Status!=GameStatus.Stopped;
            return Singleton<GameWorld>.Instance is {} world&&world!=null&&world.MainPlayer!=null;
        }
        catch{return true;}
    }

    [HideFromIl2Cpp]
    private void FailUi(Exception ex)
    {
        _retryOnHotkey=true;
        try{_overlay?.Close();}catch{}
        try{_shield?.Hide();_shield?.Dispose();}catch{}
        _shield=null;
        if(Time.unscaledTime>=_nextErrorLog)
        {
            _nextErrorLog=Time.unscaledTime+3f;
            Plugin.Logger.LogError("Quartermaster UI interrupted. Press the menu key again in Gear to retry: "+ex);
        }
    }

    public void Update()
    {
        try
        {
            _overlay??=new Overlay(Plugin.Logger);
            // Continue polling a pending delivery even when a screen transition
            // closes the overlay; never discard an ambiguous stash receipt.
            _overlay.Poll();
            bool toggle=Input.GetKeyDown(Plugin.ToggleKey.Value);
            bool local=IsOfflineLocal(), raid=IsRaidActive();
            if(raid||!local)
            {
                _overlay.Close();_shield?.Hide();
                if(toggle)Plugin.Logger.LogInfo("Quartermaster key ignored: active raid="+raid+", local session="+local);
                return;
            }
            if(toggle&&!_overlay.Locked)
            {
                if(_retryOnHotkey)
                {
                    _overlay.ResetVisuals();
                    _shield?.Dispose();_shield=null;
                    _retryOnHotkey=false;
                    Plugin.Logger.LogInfo("Reinitializing Quartermaster UI after a screen transition or error.");
                }
                if(_overlay.Open)_overlay.Close();
                // Gear/clinic transitions can leave Cursor.visible or lockState
                // stale. The active raid and local session checks above are the
                // safety boundary, not the cursor's cosmetic state.
                else _overlay.Show();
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
    public void OnDestroy(){_shield?.Dispose();_overlay?.Dispose();}
}
