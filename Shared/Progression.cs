namespace Quartermaster;

public sealed record SkillCard(string Id,string Name,int Level,double Progress);
public sealed record TraderCard(string Id,string Name,int Loyalty,int MaxLoyalty,double Standing);
public sealed record HideoutCard(string Id,string Name,int Level,int MaxLevel);
public sealed record CharacterReply
{
    public bool Ok {get;init;}
    public string Message {get;init;}="";
    public string Token {get;init;}="";
    public int Experience {get;init;}
    public int Level {get;init;}
    public int[] LevelExperience {get;init;}=[];
    public SkillCard[] Skills {get;init;}=[];
    public TraderCard[] Traders {get;init;}=[];
    public HideoutCard[] Hideout {get;init;}=[];
    public bool RequiresRestart {get;init;}
}
public record SkillChange(string Id,int Level);
public record TraderChange(string Id,int Loyalty,double Standing);
public record HideoutChange(string Id,int Level);
public record CharacterOrder
{
    public string Token {get;init;}="";
    public int? Experience {get;init;}
    public SkillChange[] Skills {get;init;}=[];
    public TraderChange[] Traders {get;init;}=[];
    public HideoutChange[] Hideout {get;init;}=[];
}
public static class Progression
{
    public const string ReadPath="/singleplayer/quartermaster/v5/character";
    public const string SavePath="/singleplayer/quartermaster/v5/character/save";
    public static bool ValidSkill(int level)=>level is >=0 and <=51;
    public static bool ValidExperience(int experience)=>experience>=0;
    public static bool ValidStanding(double standing)=>double.IsFinite(standing)&&standing>=-10&&standing<=10;
    public static int LevelFor(int experience,int[] thresholds)
    {
        if(thresholds.Length==0)return 1;
        int level=1;
        for(int i=1;i<thresholds.Length;i++) if(experience>=thresholds[i])level=i+1;else break;
        return level;
    }
}
