using System.Text.Json;
using SPTushonka.Common.Http;
using UnityEngine;

namespace Quartermaster.Client;

internal sealed partial class Overlay
{
    private CharacterReply? _character;
    private Task<CharacterReply>? _characterTask;
    private bool _savingCharacter,_confirmCharacter;
    private string _xp="",_level="",_skillQuery="";
    private int _progressTab,_progressPage;
    private readonly Dictionary<string,int> _skillEdits=new();
    private readonly Dictionary<string,TraderChange> _traderEdits=new();
    private readonly Dictionary<string,int> _hideoutEdits=new();
    private static async Task<CharacterReply> ReadCharacter()
    {
        var raw=await RequestHandler.GetJsonAsync(Progression.ReadPath).ConfigureAwait(false);
        return JsonSerializer.Deserialize<CharacterReply>(raw)??throw new InvalidOperationException("Empty character response.");
    }
    private static async Task<CharacterReply> WriteCharacter(CharacterOrder order)
    {
        var raw=await RequestHandler.PostJsonAsync(Progression.SavePath,JsonSerializer.Serialize(order)).ConfigureAwait(false);
        return JsonSerializer.Deserialize<CharacterReply>(raw)??throw new InvalidOperationException("Empty character receipt.");
    }
    private void LoadCharacter()
    {
        if(Busy||_restartRequired||_deliveryUncertain)return;
        _characterTask=ReadCharacter();_savingCharacter=false;_confirmCharacter=false;
        Status("Loading current character progression…");
    }
    private void PollCharacter()
    {
        if(_characterTask?.IsCompleted!=true)return;
        var task=_characterTask;_characterTask=null;
        bool saving=_savingCharacter;_savingCharacter=false;
        try
        {
            var response=task.GetAwaiter().GetResult();
            if(response.RequiresRestart)_restartRequired=true;
            if(response.Ok)
            {
                _character=response;_xp=response.Experience.ToString();_level=response.Level.ToString();
                _skillEdits.Clear();_traderEdits.Clear();_hideoutEdits.Clear();_confirmCharacter=false;
            }
            else if(saving){_character=null;_confirmCharacter=false;}
            Status(response.Message,response.Ok);
        }
        catch(Exception ex)
        {
            Plugin.Logger.LogError("Quartermaster character request failed: "+ex);
            _character=null;_confirmCharacter=false;
            if(saving)_restartRequired=true;
            Status(saving?"Progression save unconfirmed. Restart and check before retrying.":"Could not read character. Refresh to retry.");
        }
    }
    private void SaveCharacter()
    {
        if(_character==null||Busy||_restartRequired||_deliveryUncertain)return;
        if(!int.TryParse(_xp,out int xp)||xp<0){Status("Enter a non-negative XP value.");return;}
        if(!_confirmCharacter){_confirmCharacter=true;Status("Confirm changes. A full profile backup will be created before save.");return;}
        var order=new CharacterOrder
        {
            Token=_character.Token,Experience=xp==_character.Experience?null:xp,
            Skills=_skillEdits.Select(x=>new SkillChange(x.Key,x.Value)).ToArray(),
            Traders=_traderEdits.Values.ToArray(),
            Hideout=_hideoutEdits.Select(x=>new HideoutChange(x.Key,x.Value)).ToArray()
        };
        _savingCharacter=true;_characterTask=WriteCharacter(order);_confirmCharacter=false;Status("Creating backup and applying changes…");
    }
    private void CharacterPanel()
    {
        if(_character==null)
        {
            Empty(new Rect(16,112,688,468),"Character progression","Read the current PMC from your local SPT server.");
            if(Button(new Rect(240,565,240,40),"Load character","primary",enabled:!Busy&&!_restartRequired&&!_deliveryUncertain))LoadCharacter();
            return;
        }
        var c=_character;bool edit=!Busy&&!_restartRequired&&!_deliveryUncertain;
        Surface(new Rect(16,112,216,110),Panel,Edge,12);
        Label(new Rect(30,119,180,22),"PMC LEVEL",11,Muted,bold:true);
        Label(new Rect(28,139,92,49),c.Level.ToString(),34,AccentText,bold:true);
        _level=Field(new Rect(120,146,96,32),_level,"Level",true,edit,"qm-level");
        if(Button(new Rect(28,184,188,28),"Set level from XP table",enabled:edit,font:11))
        {
            if(int.TryParse(_level,out var n)&&n>=1&&n<=c.LevelExperience.Length){_xp=c.LevelExperience[n-1].ToString();_confirmCharacter=false;}
            else Status("Level must be 1–"+c.LevelExperience.Length+".");
        }
        Surface(new Rect(244,112,460,110),Panel,Edge,12);
        Label(new Rect(260,119,428,24),"TOTAL EXPERIENCE",11,Muted,bold:true);
        var before=_xp;_xp=Field(new Rect(260,148,280,38),_xp,"XP",true,edit,"qm-xp");
        if(before!=_xp)_confirmCharacter=false;
        int estimated=int.TryParse(_xp,out var value)&&value>=0?Progression.LevelFor(value,c.LevelExperience):c.Level;
        Label(new Rect(550,148,140,38),"Level "+estimated,16,AccentText,bold:true,center:true);
        Label(new Rect(260,191,428,20),"Saved XP: "+Protocol.Number(c.Experience),11,Muted);
        string[] tabs=["Skills","Traders","Hideout"];
        for(int i=0;i<tabs.Length;i++)
            if(Button(new Rect(16+i*130,234,124,32),tabs[i],_progressTab==i?"tabOn":"tab",font:13))
            {_progressTab=i;_progressPage=0;_confirmCharacter=false;}
        if(_progressTab==0)
        {
            var query=Field(new Rect(16,277,328,32),_skillQuery,"Search skills…",false,edit,"qm-skills");
            if(query!=_skillQuery){_skillQuery=query;_progressPage=0;}
            if(Button(new Rect(352,277,166,32),"Max all (51)",enabled:edit))
            {foreach(var skill in c.Skills)if(skill.Level!=51)_skillEdits[skill.Id]=51;else _skillEdits.Remove(skill.Id);_confirmCharacter=false;}
            if(Button(new Rect(526,277,178,32),"Discard skill changes",enabled:edit&&_skillEdits.Count>0,font:11))
            {_skillEdits.Clear();_confirmCharacter=false;}
            var rows=c.Skills.Where(s=>s.Name.Contains(_skillQuery,StringComparison.OrdinalIgnoreCase)).ToArray();
            ProgressRows(rows.Length,310,(i,r)=>
            {
                var skill=rows[i];int n=_skillEdits.GetValueOrDefault(skill.Id,skill.Level);
                Surface(r,Card,Edge,7);Label(new Rect(r.x+10,r.y,262,r.height),skill.Name,13,Ink);
                var bar=new Rect(r.x+276,r.y+7,190,19);
                Rounded(new Rect(bar.x,bar.y+6,bar.width,7),Inset,3);
                if(n>0)Rounded(new Rect(bar.x,bar.y+6,bar.width*n/51f,7),Accent,3);
                Rounded(new Rect(bar.x+bar.width*n/51f-4,bar.y+3,8,13),AccentText,4);
                var e=Event.current;
                if(edit&&bar.Contains(e.mousePosition)&&(e.type==EventType.MouseDown||e.type==EventType.MouseDrag)&&e.button==0)
                {SetSkill(skill,Math.Clamp(Mathf.RoundToInt((e.mousePosition.x-bar.x)/bar.width*51),0,51));e.Use();}
                if(Button(new Rect(r.x+482,r.y+3,34,27),"−",enabled:edit&&n>0,font:16))SetSkill(skill,n-1);
                Label(new Rect(r.x+518,r.y,85,r.height),n==51?"ELITE":n.ToString(),13,n==51?AccentText:Ink,bold:true,center:true);
                if(Button(new Rect(r.x+606,r.y+3,34,27),"+",enabled:edit&&n<51,font:16))SetSkill(skill,n+1);
                if(Button(new Rect(r.x+646,r.y+3,34,27),"51",enabled:edit&&n<51,font:11))SetSkill(skill,51);
            });
        }
        else if(_progressTab==1)
        {
            Label(new Rect(26,276,672,30),"Loyalty and standing • SPT adjusts requirements on save",12,Muted);
            ProgressRows(c.Traders.Length,310,(i,r)=>
            {
                var t=c.Traders[i];var change=_traderEdits.GetValueOrDefault(t.Id,new TraderChange(t.Id,t.Loyalty,t.Standing));
                Surface(r,Card,Edge,7);Label(new Rect(r.x+10,r.y,180,r.height),t.Name,13,Ink);
                if(Button(new Rect(r.x+188,r.y+3,32,27),"−",enabled:edit&&change.Loyalty>1,font:16))SetTrader(t,change with {Loyalty=change.Loyalty-1});
                Label(new Rect(r.x+222,r.y,75,r.height),"LL "+change.Loyalty,12,Ink,bold:true,center:true);
                if(Button(new Rect(r.x+300,r.y+3,32,27),"+",enabled:edit&&change.Loyalty<t.MaxLoyalty,font:16))SetTrader(t,change with {Loyalty=change.Loyalty+1});
                if(Button(new Rect(r.x+350,r.y+3,60,27),"−0.1",enabled:edit&&change.Standing> -10,font:11))SetTrader(t,change with {Standing=Math.Max(-10,Math.Round(change.Standing-.1,2))});
                Label(new Rect(r.x+416,r.y,120,r.height),"Rep "+change.Standing.ToString("0.00"),12,Ink,center:true);
                if(Button(new Rect(r.x+540,r.y+3,60,27),"+0.1",enabled:edit&&change.Standing<10,font:11))SetTrader(t,change with {Standing=Math.Min(10,Math.Round(change.Standing+.1,2))});
                if(Button(new Rect(r.x+608,r.y+3,72,27),"Max LL",enabled:edit&&change.Loyalty<t.MaxLoyalty,font:11))SetTrader(t,change with {Loyalty=t.MaxLoyalty});
            });
        }
        else
        {
            Label(new Rect(26,276,672,30),"Upgrade only • uses SPT's native upgrade completion",12,Muted);
            ProgressRows(c.Hideout.Length,310,(i,r)=>
            {
                var h=c.Hideout[i];int n=_hideoutEdits.GetValueOrDefault(h.Id,h.Level);
                Surface(r,Card,Edge,7);Label(new Rect(r.x+10,r.y,320,r.height),h.Name,13,Ink);
                if(Button(new Rect(r.x+342,r.y+3,35,27),"−",enabled:edit&&n>h.Level,font:16))SetHideout(h,n-1);
                Label(new Rect(r.x+382,r.y,135,r.height),n+" / "+h.MaxLevel,13,Ink,bold:true,center:true);
                if(Button(new Rect(r.x+523,r.y+3,35,27),"+",enabled:edit&&n<h.MaxLevel,font:16))SetHideout(h,n+1);
                if(Button(new Rect(r.x+568,r.y+3,112,27),"Max upgrade",enabled:edit&&n<h.MaxLevel,font:11))SetHideout(h,h.MaxLevel);
            });
        }
        bool dirty=_xp!=c.Experience.ToString()||_skillEdits.Count+_traderEdits.Count+_hideoutEdits.Count>0;
        if(Button(new Rect(16,596,142,38),"Reload",enabled:edit))LoadCharacter();
        if(Button(new Rect(166,596,142,38),"Discard all",enabled:edit&&dirty))
        {_skillEdits.Clear();_traderEdits.Clear();_hideoutEdits.Clear();_xp=c.Experience.ToString();_level=c.Level.ToString();_confirmCharacter=false;}
        if(Button(new Rect(428,596,276,38),_confirmCharacter?"Confirm & save":"Apply changes","primary",enabled:edit&&dirty))SaveCharacter();
    }
    private void SetSkill(SkillCard skill,int n){if(n==skill.Level)_skillEdits.Remove(skill.Id);else _skillEdits[skill.Id]=n;_confirmCharacter=false;}
    private void SetTrader(TraderCard trader,TraderChange c){if(c.Loyalty==trader.Loyalty&&c.Standing==trader.Standing)_traderEdits.Remove(c.Id);else _traderEdits[c.Id]=c;_confirmCharacter=false;}
    private void SetHideout(HideoutCard h,int n){if(n==h.Level)_hideoutEdits.Remove(h.Id);else _hideoutEdits[h.Id]=n;_confirmCharacter=false;}
    private void ProgressRows(int count,float y,Action<int,Rect> draw)
    {
        const int rows=7;int last=Math.Max(0,count-rows);_progressPage=Math.Clamp(_progressPage,0,last);
        if(Event.current.type==EventType.ScrollWheel&&new Rect(16,y,688,248).Contains(Event.current.mousePosition))
        {_progressPage=Math.Clamp(_progressPage+Math.Sign(Event.current.delta.y),0,last);Event.current.Use();}
        for(int i=0;i<rows&&i+_progressPage<count;i++)draw(i+_progressPage,new Rect(16,y+35*i,688,33));
        if(Button(new Rect(240,558,40,30),"‹",enabled:_progressPage>0,font:18))_progressPage=Math.Max(0,_progressPage-rows);
        Label(new Rect(285,558,150,30),count==0?"No entries":(_progressPage+1)+"–"+Math.Min(count,_progressPage+rows)+" / "+count,12,Muted,center:true);
        if(Button(new Rect(440,558,40,30),"›",enabled:_progressPage<last,font:18))_progressPage=Math.Min(last,_progressPage+rows);
    }
}
