using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Web.Models.Profiles;
using SPTarkov.Server.Web.Services;

namespace Quartermaster.Server;

public sealed record ServerCharacterOrder : CharacterOrder,IRequestData;

[Injectable(TypePriority=OnLoadOrder.Routers)]
public sealed class CharacterRouter(JsonUtil json, CharacterService service):StaticRouter(json,
[
    new RouteAction<EmptyRequestData>(Progression.ReadPath,(url,info,session,output,ct)=>ValueTask.FromResult(service.Read(session))),
    new RouteAction<ServerCharacterOrder>(Progression.SavePath,async (url,info,session,output,ct)=>await service.Save(session,info))
]) {}

[Injectable(InjectionType.Singleton)]
public sealed class CharacterService(ProfileEditorService editor,ProfileHelper levels,SaveServer saves,IHttpContextAccessor http,ISptLogger<CharacterService> log)
{
    private readonly SemaphoreSlim _gate=new(1,1);
    // Each token represents the exact values read by the menu; only one save
    // is accepted per token. Repeat requests return the original receipt.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<MongoId,(string Token,ProfileEditModel Original)> _snapshots=new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<MongoId,(string Token,string Receipt)> _receipts=new();
    private static string Json(CharacterReply x)=>JsonSerializer.Serialize(x);
    private static string Fail(string message,bool restart=false)=>Json(new(){Message=message,RequiresRestart=restart});
    private bool Local()
    {
        var address=http.HttpContext?.Connection.RemoteIpAddress;
        if(address?.IsIPv4MappedToIPv6==true)address=address.MapToIPv4();
        return address!=null&&IPAddress.IsLoopback(address);
    }
    private bool Ready(MongoId session)=>saves.ProfileExists(session)&&!saves.IsProfileInvalidOrUnloadable(session);
    private CharacterReply Snapshot(MongoId session,ProfileEditModel model,string message)
    {
        string token=Guid.NewGuid().ToString("N");
        _snapshots[session]=(token,model);
        var max=editor.MaxCharacterLevel;
        int baseXp=levels.GetExperience(1)??0;
        int[] xp=Enumerable.Range(1,max).Select(l=>Math.Max(0,(levels.GetExperience(l)??baseXp)-baseXp)).ToArray();
        return new(){Ok=true,Message=message,Token=token,Experience=model.PmcExperience??0,Level=model.PmcLevel??1,
            LevelExperience=xp,Skills=model.Skills.Select(s=>new SkillCard(s.Id,s.Label,s.Level,s.ProgressInLevel)).ToArray(),
            Traders=model.Traders.Select(t=>new TraderCard(t.Id,t.Label,t.LoyaltyLevel,t.MaxLoyaltyLevel,t.Standing)).ToArray(),
            Hideout=model.HideoutAreas.Select(h=>new HideoutCard(h.Type,h.Label,h.Level,h.MaxLevel)).ToArray()};
    }
    public string Read(MongoId session)
    {
        if(!Local())return Fail("Local connections only.");
        if(!_gate.Wait(0))return Fail("Character save in progress. Try again shortly.");
        try
        {
            if(!Ready(session))return Fail("No active PMC profile.");
            if(editor.IsInRaid(session))return Fail("Progression is unavailable during raids.");
            var model=editor.BuildEditModel(session);
            if(!model.HasCharacter)return Fail("Create your PMC first.");
            return Json(Snapshot(session,model,"Character loaded."));
        }
        catch(Exception ex){log.Error("[Quartermaster] Character read failed: "+ex);return Fail("Character unavailable; check server log.");}
        finally{_gate.Release();}
    }
    public async Task<string> Save(MongoId session,ServerCharacterOrder order)
    {
        if(!Local())return Fail("Local connections only.");
        await _gate.WaitAsync();
        try
        {
            if(_receipts.TryGetValue(session,out var receipt)&&receipt.Token==order.Token)return receipt.Receipt;
            if(!Ready(session)||editor.IsInRaid(session))return Fail("Use the character editor outside raids.");
            if(!_snapshots.TryGetValue(session,out var snap)||snap.Token!=order.Token)return Fail("Refresh character before applying changes.");
            if(order.Skills==null||order.Traders==null||order.Hideout==null)return Fail("Invalid edit request.");
            if(order.Experience is int exp&&!Progression.ValidExperience(exp))return Fail("XP must be non-negative.");
            if(order.Skills.Length>snap.Original.Skills.Count||order.Traders.Length>snap.Original.Traders.Count||order.Hideout.Length>snap.Original.HideoutAreas.Count)return Fail("Too many changes.");
            if(order.Skills.Select(x=>x.Id).Distinct().Count()!=order.Skills.Length||order.Traders.Select(x=>x.Id).Distinct().Count()!=order.Traders.Length||order.Hideout.Select(x=>x.Id).Distinct().Count()!=order.Hideout.Length)return Fail("Duplicate edits.");
            var edited=snap.Original.Clone();
            if(order.Experience.HasValue)edited.PmcExperience=order.Experience;
            foreach(var change in order.Skills)
            {
                var skill=edited.Skills.FirstOrDefault(x=>x.Id==change.Id);
                if(skill==null||!Progression.ValidSkill(change.Level))return Fail("Invalid skill or level.");
                if(skill.Level!=change.Level){skill.Level=change.Level;skill.ProgressInLevel=0;}
            }
            foreach(var change in order.Traders)
            {
                var trader=edited.Traders.FirstOrDefault(x=>x.Id==change.Id);
                if(trader==null||change.Loyalty<1||change.Loyalty>trader.MaxLoyaltyLevel||!Progression.ValidStanding(change.Standing))return Fail("Invalid trader change.");
                trader.LoyaltyLevel=change.Loyalty;trader.Standing=change.Standing;
            }
            foreach(var change in order.Hideout)
            {
                var area=edited.HideoutAreas.FirstOrDefault(x=>x.Type==change.Id);
                // Upgrade only; downgrading could remove stash capacity or bonuses.
                if(area==null||change.Level<area.Level||change.Level>area.MaxLevel)return Fail("Invalid hideout upgrade.");
                area.Level=change.Level;
            }
            var errors=editor.Validate(edited);
            if(errors.Count!=0)return Fail("SPT rejected this edit: "+errors[0].Key);
            // Re-read and compare only touched values to avoid replacing new progress.
            var live=editor.BuildEditModel(session);
            if(order.Experience.HasValue&&live.PmcExperience!=snap.Original.PmcExperience||
                order.Skills.Any(c=>live.Skills.FirstOrDefault(s=>s.Id==c.Id)?.TotalProgress!=snap.Original.Skills.First(s=>s.Id==c.Id).TotalProgress)||
                order.Traders.Any(c=>{var t=live.Traders.FirstOrDefault(s=>s.Id==c.Id);var b=snap.Original.Traders.First(s=>s.Id==c.Id);return t==null||t.LoyaltyLevel!=b.LoyaltyLevel||t.Standing!=b.Standing;})||
                order.Hideout.Any(c=>live.HideoutAreas.FirstOrDefault(h=>h.Type==c.Id)?.Level!=snap.Original.HideoutAreas.First(h=>h.Type==c.Id).Level))
                return Fail("Profile changed since you opened the editor. Refresh and try again.");
            // Save with the official service, then create a separate backup copy.
            // If copying fails, do not edit the profile.
            await saves.SaveProfileAsync(session);
            var source=Path.Combine("user","profiles",session+".json");
            var directory=Path.Combine("user","quartermaster-backups");
            Directory.CreateDirectory(directory);
            var backup=Path.Combine(directory,session+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]+".json");
            File.Copy(source,backup,false);
            if(editor.IsInRaid(session))return Fail("Raid started before save; edit cancelled.");
            // Use the built-in SPT save and live notification pipeline.
            _snapshots.TryRemove(session,out _);
            string result;
            try
            {
                var notes=await editor.SaveEditsAsync(snap.Original,edited);
                var model=editor.BuildEditModel(session);
                var restart=notes.Any(n=>n.Key is "profiles-live-relog" or "profiles-live-in-raid");
                result=Json(Snapshot(session,model,restart?"Saved. Restart the game to reload progression.":"Saved. Reopen Character to see updated progression.") with {RequiresRestart=restart});
            }
            catch(Exception ex)
            {
                log.Error("[Quartermaster] Character save uncertain: "+ex);
                result=Fail("Save could not be confirmed. Restart and check progression before retrying.",true);
            }
            _receipts[session]=(order.Token,result);
            return result;
        }
        catch(Exception ex){log.Error("[Quartermaster] Character edit refused: "+ex);return Fail("Edit cancelled; check the SPT server log.");}
        finally{_gate.Release();}
    }
}
