using System.Reflection;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace Quartermaster.Client;

// Optional compatibility with the two supported selection-box implementations.
// Only intercept the start-of-selection hit test, not the game's inventory
// operations or drag events. No dependency on either mod.
internal static class SelectionCompatibility
{
    private static readonly Dictionary<MethodBase,SelectionStartPatch> Patched=[];
    internal static Rect Window;
    internal static bool Visible;
    internal static void Install()
    {
        foreach(var assembly in AppDomain.CurrentDomain.GetAssemblies())
        foreach(var (name,method,parameter) in new[]{
            ("MultiSelect.SelectionBox","IsClickable",typeof(Vector2)),
            ("UIFixes.DrawMultiSelect","IsBlocked",typeof(GameObject)),
            ("UIFixes.DrawMultiSelect","IsClickable",typeof(GameObject))})
        {
            try
            {
                var type=assembly.GetType(name,false);
                var target=type?.GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public,null,[parameter],null);
                if(target==null||target.ReturnType!=typeof(bool)||Patched.ContainsKey(target))continue;
                var patch=new SelectionStartPatch(target);
                patch.Enable();Patched.Add(target,patch);
                Plugin.Logger.LogInfo("Quartermaster selection-box compatibility: "+name+"."+method);
            }
            catch(Exception e){Plugin.Logger.LogDebug("Selection compatibility skipped: "+e.Message);}
        }
    }
    internal static bool BlockStart(ref bool __result)
    {
        if(!Visible)return true;
        var mouse=Input.mousePosition;
        if(!Window.Contains(new Vector2(mouse.x,Screen.height-mouse.y)))return true;
        __result=true;return false;
    }
    internal static void Dispose()
    {foreach(var patch in Patched.Values)try{patch.Disable();}catch{}Patched.Clear();Visible=false;}
}


internal sealed class SelectionStartPatch(MethodBase method)
    : ModulePatch("com.mikkel.quartermaster.selection."+method.DeclaringType?.FullName+"."+method.Name)
{
    protected override MethodBase GetTargetMethod()=>method;
    [PatchPrefix] private static bool Before(ref bool __result)=>SelectionCompatibility.BlockStart(ref __result);
}
