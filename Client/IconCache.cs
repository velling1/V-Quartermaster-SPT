using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using System.Reflection;
using UnityEngine;

namespace Quartermaster.Client;

// Ask the same factory that native inventory cards use. Its API converts
// item grid cells into pixel dimensions before asking the renderer.
internal sealed class IconCache
{
    private readonly Dictionary<string,(Item Item,ItemIcon Icon)> _icons=new();
    private readonly Dictionary<string,float> _failed=new();
    private readonly Queue<string> _order=new();
    private float _nextRequest;

    // Never start asynchronous game rendering in an IMGUI Repaint callback.
    public void Tick(IEnumerable<ItemCard> visible)
    {
        if(Time.unscaledTime<_nextRequest)return;
        var factory=Singleton<ItemFactory>.Instance;
        if(factory==null||Singleton<ItemIconCreator>.Instance==null)return;
        foreach(var card in visible)
        {
            if(_icons.TryGetValue(card.Id,out var existing))
            {
                IconRecovery.Observe(existing.Item,existing.Icon,1);
                continue;
            }
            if(_failed.TryGetValue(card.Id,out var retry)&&Time.unscaledTime<retry)continue;
            _nextRequest=Time.unscaledTime+.12f;
            try
            {
                var item=card.Assembly!=null?AssemblyCapture.Preview(card.Assembly):card.IsPreset?factory.GetPresetItem(card.Id):null;
                item??=factory.CreateAndFillItem(new MongoID(card.Id));
                if(item==null)throw new InvalidOperationException("No item created");
                var icon=ItemViewFactory.LoadItemIcon(item,1,false);
                if(icon==null)throw new InvalidOperationException("No icon returned");
                _failed.Remove(card.Id);
                _icons[card.Id]=(item,icon);
                IconRecovery.Observe(item,icon,1);
                _order.Enqueue(card.Id);
                if(_order.Count>150)_icons.Remove(_order.Dequeue());
            }
            catch(Exception ex)
            {
                _failed[card.Id]=Time.unscaledTime+20;
                Plugin.Logger.LogWarning("Preview request failed: "+card.Id+" "+ex.Message);
            }
            break;
        }
    }

    public Sprite? Get(ItemCard card)
    {
        if(!_icons.TryGetValue(card.Id,out var entry))return null;
        return IconRecovery.GetUsable(entry.Icon);
    }
    public string Status(ItemCard card)=>_failed.ContainsKey(card.Id)?"Preview unavailable":
        _icons.ContainsKey(card.Id)?"Loading preview…":"Waiting for preview…";
    public void Clear(){_icons.Clear();_failed.Clear();_order.Clear();}
}

// v0.2 could cache a 1-4 pixel sprite under the game's normal icon hash.
// Regenerate only objectively undersized icons; do not clear or alter the
// user's global cache, and keep native item views informed of replacements.
internal static class IconRecovery
{
    private sealed record Observation(Item Item,ItemIcon Icon,int Scale,float Since);
    private sealed record Repair(ItemIcon Old,ItemIcon New,float Started);
    private static readonly Dictionary<int,Observation> Pending=new();
    private static readonly Dictionary<int,Repair> Repairs=new();
    private static readonly HashSet<int> Completed=new();
    private static float _next;
    internal static bool IsTiny(Sprite? sprite)
    {
        try{return sprite!=null&&(sprite.rect.width<16||sprite.rect.height<16);}
        catch{return false;}
    }
    internal static Sprite? GetUsable(ItemIcon icon)
    {
        try
        {
            var sprite=Repairs.TryGetValue(icon.Hash,out var replacement)?replacement.New.Sprite:null;
            if(sprite!=null&&!IsTiny(sprite)&&sprite.texture!=null)return sprite;
            sprite=icon.Sprite;
            return sprite!=null&&!IsTiny(sprite)&&sprite.texture!=null?sprite:null;
        }
        catch{return null;}
    }
    internal static ItemIcon ReplacementOrOriginal(ItemIcon original)
    {
        try
        {
            if(original!=null&&Runner.IsOfflineLocal()&&!Runner.IsRaidActive()
                &&Repairs.TryGetValue(original.Hash,out var repair)&&repair.New!=null
                &&repair.New.Hash==original.Hash&&repair.New.Sprite is {} sprite&&!IsTiny(sprite)&&sprite.texture!=null)
                return repair.New;
        }
        catch{}
        return original!;
    }
    internal static void Observe(Item item,ItemIcon icon,int scale)
    {
        try
        {
            if(item==null||icon==null||scale<1||scale>4||!Runner.IsOfflineLocal()||Runner.IsRaidActive())return;
            var hash=icon.Hash;
            if(Repairs.ContainsKey(hash)||Completed.Contains(hash)||Pending.ContainsKey(hash))return;
            var sprite=icon.Sprite;
            if(sprite!=null&&!IsTiny(sprite))return;
            if(Pending.Count>=192)return;
            Pending[hash]=new(item,icon,scale,Time.unscaledTime);
        }
        catch(Exception ex){Plugin.Logger.LogDebug("Icon observation skipped: "+ex.Message);}
    }
    internal static void Tick()
    {
        if(Time.unscaledTime<_next)return;
        _next=Time.unscaledTime+.33f;
        try
        {
            // If regeneration returned a different resource, refresh any still-visible native views.
            foreach(var pair in Repairs.ToArray())
            {
                var rep=pair.Value;var sprite=rep.New.Sprite;
                if(Completed.Contains(pair.Key))continue;
                if(sprite!=null&&!IsTiny(sprite))
                {
                    Completed.Add(pair.Key);
                    if(rep.Old.Pointer!=rep.New.Pointer)
                    {
                        foreach(var view in UnityEngine.Object.FindObjectsByType<ItemView>(FindObjectsSortMode.None))
                            if(view!=null&&view._itemIcon!=null&&view._itemIcon.Hash==pair.Key&&view.Item!=null)
                                try{view.RefreshIcon();}catch(Exception e){Plugin.Logger.LogDebug("Native icon refresh: "+e.Message);}
                    }
                    Plugin.Logger.LogInfo("Repaired cached thumbnail "+pair.Key+" ("+sprite.rect.width+"x"+sprite.rect.height+")");
                }
                else if(Time.unscaledTime-rep.Started>30)
                {Completed.Add(pair.Key);Plugin.Logger.LogWarning("Thumbnail regeneration did not finish: "+pair.Key);}
            }
            if(Repairs.Count>=256)return;
            foreach(var pair in Pending.ToArray())
            {
                var o=pair.Value;
                var sprite=o.Icon.Sprite;
                if(sprite==null){if(Time.unscaledTime-o.Since>30)Pending.Remove(pair.Key);continue;}
                if(!IsTiny(sprite)){Pending.Remove(pair.Key);continue;}
                if(Time.unscaledTime-o.Since<1)continue;
                Pending.Remove(pair.Key);
                // Register as in-flight before the native call can invoke our postfix.
                Completed.Add(pair.Key);
                try
                {
                    var updated=ItemViewFactory.LoadItemIcon(o.Item,o.Scale,true);
                    if(updated==null)throw new InvalidOperationException("No regenerated icon returned");
                    Repairs[pair.Key]=new(o.Icon,updated,Time.unscaledTime);
                    Completed.Remove(pair.Key);
                    Plugin.Logger.LogInfo("Regenerating undersized native thumbnail "+pair.Key+" ("+sprite.rect.width+"x"+sprite.rect.height+")");
                }
                catch(Exception e){Plugin.Logger.LogWarning("Could not regenerate thumbnail "+pair.Key+": "+e.Message);}
                break;
            }
        }
        catch(Exception ex){Plugin.Logger.LogDebug("Icon recovery skipped: "+ex.Message);}
    }
    internal static void Clear(){Pending.Clear();Repairs.Clear();Completed.Clear();}
}

// A native stash view may request an old undersized cached sprite before the
// Quartermaster catalogue does. Observe the request and reuse a verified repaired sprite.
internal sealed class ObserveNativeIcons : ModulePatch
{
    protected override MethodBase GetTargetMethod()=>AccessTools.Method(typeof(ItemViewFactory),
        nameof(ItemViewFactory.LoadItemIcon),new[]{typeof(Item),typeof(int),typeof(bool)});
    [PatchPostfix] private static void After(Item __0,int __1,bool __2,ref ItemIcon __result)
    {
        if(__result==null)return;
        if(!__2)__result=IconRecovery.ReplacementOrOriginal(__result);
        IconRecovery.Observe(__0,__result,__1);
    }
}
