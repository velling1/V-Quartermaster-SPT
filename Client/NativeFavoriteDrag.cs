using System.Reflection;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Quartermaster.Client;

// A favorite stores template IDs and attachment slots only. The native item
// remains untouched. Let OnEndDrag perform vanilla drag cleanup;
// intercept ProcessItem only when the drop is on our Favorites target.
internal static class NativeFavoriteDrag
{
    internal static Overlay? ActiveOverlay;
    internal static bool ProcessReady;
    private static string? _acceptedItem;
    private static int _acceptedFrame=-1;

    private static bool IsInStash(Item item,ItemAddress? dragSource=null)
    {
        if(Runner.CurrentScreen()!=EFT.UI.Screens.EEftScreenType.Inventory||Runner.IsHideout()||Runner.IsRaidActive())return false;
        var screen=UnityEngine.Object.FindFirstObjectByType<InventoryScreen>();
        var stash=screen?._profile?.Inventory?.Stash;
        if(screen==null||!screen.gameObject.activeInHierarchy||screen.CurrentTab!=EInventoryTab.Gear||stash==null)return false;
        // Also allow items inside containers in the main stash.
        var parent=(item.Parent??dragSource)?.Container?.ParentItem;
        for(int i=0;i<64&&parent!=null;i++)
        {
            if(parent.Id==stash.Id)return true;
            parent=parent.Parent?.Container?.ParentItem;
        }
        return false;
    }

    private static DragItemContext? GetDrag(ItemView view)
    {
        var local=view.DraggedItemView?.ItemContext;
        if(local?.Item!=null)return local;
        var active=ItemUiContext.Instance?._dragItemContext;
        return active?.Item!=null&&view.Item!=null&&active.Item.Id==view.Item.Id?active:null;
    }

    internal static void Begin(ItemView view,PointerEventData e)
    {
        try
        {
            var overlay=ActiveOverlay;
            var drag=GetDrag(view);var item=drag?.Item;
            if(!ProcessReady||overlay?.Open!=true||e.button!=PointerEventData.InputButton.Left||item==null||!IsInStash(item,drag?.ItemAddress))return;
            overlay.BeginNativeFavorite(item.StringTemplateId);
        }
        catch(Exception ex){Plugin.Logger.LogDebug("Native favorite drag start: "+ex.Message);}
    }

    private static bool Accept(DragItemContext? drag,PointerEventData e)
    {
        try
        {
            var overlay=ActiveOverlay;var item=drag?.Item;
            if(!ProcessReady||overlay?.Open!=true||e.button!=PointerEventData.InputButton.Left||item==null||!Runner.IsOfflineLocal())return false;
            var mouse=new Vector2(e.position.x,Screen.height-e.position.y);
            // ProcessItem may be called immediately after OnEndDrag's prefix.
            if(_acceptedFrame==Time.frameCount&&_acceptedItem==item.Id&&overlay.IsFavoriteDropPoint(mouse))return true;
            if(!overlay.IsFavoriteDropPoint(mouse)||!IsInStash(item,drag?.ItemAddress))return false;
            // Save the full slot layout before the native drag is cancelled.
            try{overlay.AcceptNativeFavorite(item.StringTemplateId,AssemblyCapture.Capture(item));}
            catch(Exception ex){Plugin.Logger.LogWarning("Favorite build capture failed: "+ex.Message);overlay.NativeFavoriteFailed();}
            _acceptedItem=item.Id;_acceptedFrame=Time.frameCount;
            return true;
        }
        catch(Exception ex){Plugin.Logger.LogDebug("Native favorite drop: "+ex.Message);return false;}
    }

    internal static DragItemContext? End(ItemView view,PointerEventData e)
    {
        try
        {
            // Use the live dragged item, not an ordinary mouse click on an
            // inventory view. If another mod ended the drag, do not grab it.
            var drag=GetDrag(view);
            if(drag?.Item!=null&&Accept(drag,e))
            {
                return drag;
            }
        }
        catch(Exception ex){Plugin.Logger.LogDebug("Native favorite drag end: "+ex.Message);}
        finally{ActiveOverlay?.EndNativeFavorite();}
        return null;
    }
    // ProcessItem normally participates in ending a drag. Suppressing it
    // without notifying the native source leaves the item's drag flag set.
    private static void CancelDrag(DragItemContext context)
    {
        try{if(!context.Cancelled)context.DragCancelled();}
        catch(Exception ex){Plugin.Logger.LogWarning("Native favorite cancel: "+ex.Message);}
    }
    internal static bool AllowProcess(DragItemContext context,PointerEventData e)
    {
        if(!Accept(context,e))return true;
        CancelDrag(context);
        return false;
    }
    internal static void Finish(ItemView view,DragItemContext? accepted)
    {
        if(accepted==null)return;
        try
        {
            // Let the game finish disposing its dragged view first. If the
            // original source still reports a drag, release that source's
            // state through the native callback, not an inventory mutation.
            if(view!=null&&!view.IsKilled&&view.BeingDragged)
            {
                CancelDrag(accepted);
                if(view.BeingDragged)view.ItemContext?.DragCancelled();
                if(view.BeingDragged)view.DragStateHandler(false);
            }
        }
        catch(Exception ex){Plugin.Logger.LogWarning("Native favorite cleanup: "+ex.Message);}
    }
    internal static void Clear(){ActiveOverlay=null;_acceptedFrame=-1;_acceptedItem=null;}
}

internal sealed class NativeFavoriteBeginPatch:ModulePatch
{
    protected override MethodBase GetTargetMethod()=>AccessTools.Method(typeof(ItemView),nameof(ItemView.OnBeginDrag),[typeof(PointerEventData)]);
    [PatchPostfix] private static void After(ItemView __instance,PointerEventData __0)=>NativeFavoriteDrag.Begin(__instance,__0);
}
internal sealed class NativeFavoriteEndPatch:ModulePatch
{
    protected override MethodBase GetTargetMethod()=>AccessTools.Method(typeof(ItemView),nameof(ItemView.OnEndDrag),[typeof(PointerEventData)]);
    [PatchPrefix,HarmonyPriority(Priority.First)] private static void Before(ItemView __instance,PointerEventData __0,out DragItemContext? __state)=>__state=NativeFavoriteDrag.End(__instance,__0);
    [PatchPostfix,HarmonyPriority(Priority.Last)] private static void After(ItemView __instance,DragItemContext? __state)=>NativeFavoriteDrag.Finish(__instance,__state);
}
internal sealed class NativeFavoriteProcessPatch:ModulePatch
{
    protected override MethodBase GetTargetMethod()=>AccessTools.Method(typeof(ItemView),nameof(ItemView.ProcessItem),[typeof(DragItemContext),typeof(PointerEventData)]);
    [PatchPrefix,HarmonyPriority(Priority.First)] private static bool Before(DragItemContext __0,PointerEventData __1)=>NativeFavoriteDrag.AllowProcess(__0,__1);
}
