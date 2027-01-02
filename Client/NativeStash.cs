using System.Reflection;
using System.Text.Json;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Patching;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Quartermaster.Client;

// Use only the active PMC's existing profile updater; don't create another controller.
internal static class NativeStash
{
    internal sealed record Target(ProfileUpdatesHandler Handler, string StashId, int? X, int? Y, bool Rotate)
    {
        public StashDrop Order => new(StashId,X,Y,Rotate);
    }
    private static readonly Dictionary<string,ProfileUpdatesHandler> Handlers=new();

    internal static void Capture(ProfileUpdatesHandler h)
    {
        try
        {
            if(h?._profile?.Inventory?.Stash is { } stash && h._inventoryController!=null)
                Handlers[stash.Id]=h;
        }
        catch(Exception e){Plugin.Logger.LogDebug("Updater capture: "+e.Message);}
    }
    internal static bool TryCurrent(out Target? target,out string error)
    {
        target=null;
        error="Open the main Gear tab for direct stash delivery, or use Messenger here.";
        try
        {
            if(Runner.IsRaidActive()||Runner.IsHideout()||Runner.CurrentScreen()!=EFT.UI.Screens.EEftScreenType.Inventory)return false;
            var screen=UnityEngine.Object.FindFirstObjectByType<InventoryScreen>();
            if(screen==null || !screen.gameObject.activeInHierarchy || screen.CurrentTab!=EInventoryTab.Gear || screen._isInventoryBlocked) return false;
            var profile=screen._profile;
            var stash=profile?.Inventory?.Stash;
            if(stash==null || screen._inventoryController==null)return false;
            if(!Handlers.TryGetValue(stash.Id,out var handler)||handler==null||
                handler._profile?.Id!=profile!.Id || handler._inventoryController==null ||
                handler._inventoryController.Pointer!=screen._inventoryController.Pointer)
            {
                error="Native inventory updater is not ready. Move one existing item or reopen Gear, then try again.";
                return false;
            }
            target=new Target(handler,stash.Id,null,null,false);
            error="";
            return true;
        }
        catch(Exception ex){Plugin.Logger.LogDebug("Stash unavailable: "+ex.Message);return false;}
    }

    internal static bool TryTarget(Vector2 mouse,bool rotate,out Target? target,out string error)
    {
        if(!TryCurrent(out target,out error))return false;
        try
        {
            var es=EventSystem.current;
            if(es==null){error="The inventory input system isn't ready.";target=null;return false;}
            var pointer=new PointerEventData(es){position=mouse};
            var hits=new Il2CppSystem.Collections.Generic.List<RaycastResult>();
            es.RaycastAll(pointer,hits);
            GridView? view=null;
            // Do not skip other topmost UI panels or accept drops on equipment, containers or sorting tables.
            if(hits.Count>0 && hits[0].gameObject!=null)
                view=hits[0].gameObject.GetComponentInParent<GridView>();
            if(view==null||view.Grid==null||view.Grid.ParentItem?.Id!=target!.StashId)
            {error="Drop onto the visible main stash grid, not another window.";target=null;return false;}
            var rect=view._rectTransform;
            if(rect==null)rect=view.GetComponent<RectTransform>();
            if(rect==null){error="Stash grid bounds unavailable.";target=null;return false;}
            var canvas=view.GetComponentInParent<Canvas>();
            Camera? camera=canvas!=null&&canvas.renderMode!=RenderMode.ScreenSpaceOverlay?canvas.worldCamera:null;
            if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect,mouse,camera,out var point))
            {error="Couldn't identify the target cell.";target=null;return false;}
            var bounds=rect.rect;
            if(bounds.width<=0||bounds.height<=0||!bounds.Contains(point)||
                view.Grid.GridWidth<=0||view.Grid.GridHeight<=0)
            {error="Drop inside the stash grid.";target=null;return false;}
            int x=Mathf.FloorToInt((point.x-bounds.xMin)/bounds.width*view.Grid.GridWidth);
            int y=Mathf.FloorToInt((bounds.yMax-point.y)/bounds.height*view.Grid.GridHeight);
            if(x<0||y<0||x>=view.Grid.GridWidth||y>=view.Grid.GridHeight)
            {error="Drop inside the stash grid.";target=null;return false;}
            target=target with {X=x,Y=y,Rotate=rotate};
            error="";
            return true;
        }
        catch(Exception ex){Plugin.Logger.LogDebug("Grid target failure: "+ex.Message);error="No safe stash cell could be identified. Use Auto-place or Messenger.";target=null;return false;}
    }

    internal static bool Apply(Target target,DeliveryReply reply,out string error)
    {
        error="Stash saved on server; restart the game before moving more items.";
        if(reply.StashId!=target.StashId||string.IsNullOrEmpty(reply.StashItemsJson))return false;
        try
        {
            var handler=target.Handler;
            var profile=handler._profile;
            var stash=profile?.Inventory?.Stash;
            if(stash==null||stash.Id!=target.StashId||Runner.IsRaidActive()||Runner.IsHideout())return false;
            if(!TryCurrent(out var current,out _)||current==null||current.Handler.Pointer!=handler.Pointer)return false;
            using var doc=JsonDocument.Parse(reply.StashItemsJson);
            var values=doc.RootElement.EnumerateArray().ToArray();
            if(values.Length==0)return false;
            var ids=values.Select(x=>x.GetProperty("_id").GetString()!).ToHashSet(StringComparer.Ordinal);
            if(ids.Count!=values.Length)return false;
            var roots=values.Where(x=>x.TryGetProperty("parentId",out var p)&&p.ValueKind==JsonValueKind.String&&p.GetString()==target.StashId).ToArray();
            if(roots.Length==0)return false;

            HashSet<string> Existing()
            {
                var set=new HashSet<string>(StringComparer.Ordinal);
                foreach(var item in profile!.Inventory.AllRealPlayerItems) if(item!=null)set.Add(item.Id);
                // The root stash grid is authoritative for the generated root items.
                foreach(var item in stash.Grid.Items) if(item!=null)set.Add(item.Id);
                return set;
            }
            bool RootsAtExpectedCells()
            {
                var wanted=roots.ToDictionary(x=>x.GetProperty("_id").GetString()!);
                var count=0;
                foreach(var item in stash.Grid.Items)
                {
                    if(item==null||!wanted.TryGetValue(item.Id,out var val))continue;
                    var loc=stash.Grid.GetItemLocation(item);
                    var saved=val.GetProperty("location");
                    if(loc==null||loc.x!=saved.GetProperty("x").GetInt32()||loc.y!=saved.GetProperty("y").GetInt32())return false;
                    count++;
                }
                return count==roots.Length;
            }
            var before=Existing();
            int present=ids.Count(before.Contains);
            if(present==ids.Count)
            {
                if(!RootsAtExpectedCells())return false;
                error="";return true; // repeated receipt, already applied
            }
            if(present!=0)return false;

            var flat=new Il2CppReferenceArray<JsonType.FlatItem>(values.Length);
            for(int i=0;i<values.Length;i++)
            {
                var v=values[i];
                var f=new JsonType.FlatItem{_id=new MongoID(v.GetProperty("_id").GetString()),_tpl=new MongoID(v.GetProperty("_tpl").GetString())};
                if(v.TryGetProperty("parentId",out var parent)&&parent.ValueKind==JsonValueKind.String)
                    f.parentId=new Il2CppSystem.Nullable<MongoID>(new MongoID(parent.GetString()));
                if(v.TryGetProperty("slotId",out var slot)&&slot.ValueKind==JsonValueKind.String)f.slotId=slot.GetString();
                if(v.TryGetProperty("location",out var loc)&&loc.ValueKind!=JsonValueKind.Null)
                    f.location=new UnparsedData{JToken=Newtonsoft.Json.Linq.JToken.Parse(loc.GetRawText())};
                if(v.TryGetProperty("upd",out var upd)&&upd.ValueKind!=JsonValueKind.Null)
                    f.upd=new UnparsedData{JToken=Newtonsoft.Json.Linq.JToken.Parse(upd.GetRawText())};
                flat[i]=f;
            }
            // Native updater takes an ItemEvent-shaped delta. No synthetic client moves.
            var changes=new StashChangesResponse {@new=flat,change=new Il2CppReferenceArray<JsonType.FlatItem>(0),del=new Il2CppReferenceArray<JsonType.FlatItem>(0)};
            handler.ApplyStashChanges(changes,new Il2CppSystem.Collections.Generic.Dictionary<EAreaType,HideoutAreaStashInfo>());
            if(!ids.All(Existing().Contains)||!RootsAtExpectedCells())return false;
            error="";
            return true;
        }
        catch(Exception ex){Plugin.Logger.LogError("Native stash sync failed: "+ex);return false;}
    }

    internal static void Clear()=>Handlers.Clear();
}

internal sealed class CaptureUpdaterCtor : ModulePatch
{
    protected override MethodBase GetTargetMethod()=>AccessTools.Constructor(typeof(ProfileUpdatesHandler),new[]
    {
        typeof(Profile),typeof(OfflineInventoryController),typeof(EFT.Quests.QuestControllerClientBackend),
        typeof(EFT.SeasonalRewards.SeasonalRewardControllerClientBackend),typeof(EFT.UI.Ragfair.RagFair)
    });
    [PatchPostfix] private static void After(ProfileUpdatesHandler __instance)=>NativeStash.Capture(__instance);
}
internal sealed class CaptureUpdaterActivity : ModulePatch
{
    protected override MethodBase GetTargetMethod()=>AccessTools.Method(typeof(ProfileUpdatesHandler),"EFT.IProfileUpdatesHandler.UpdateProfile");
    [PatchPostfix] private static void After(ProfileUpdatesHandler __instance)=>NativeStash.Capture(__instance);
}
