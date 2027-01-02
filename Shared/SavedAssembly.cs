using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Quartermaster;

// Only template IDs and named attachment/plate slots; no original item IDs,
// ammunition, container contents, durability or user inventory state.
public sealed record AssemblyPart(string Template,int Parent,string Slot);
public static class SavedAssembly
{
    public const int Limit=128;
    public const int FavoriteLimit=100;
    public static bool Valid(AssemblyPart[]? parts)
    {
        if(parts is not {Length:>0 and <=Limit})return false;
        var used=new HashSet<(int,string)>();
        for(int i=0;i<parts.Length;i++)
        {
            var p=parts[i];
            if(p==null||p.Template==null||p.Template.Length!=24||!p.Template.All(Uri.IsHexDigit)||p.Slot==null)return false;
            if(i==0){if(p.Parent!=-1||p.Slot.Length!=0)return false;}
            else if(p.Parent<0||p.Parent>=i||string.IsNullOrWhiteSpace(p.Slot)||p.Slot.Length>100||!used.Add((p.Parent,p.Slot)))return false;
        }
        return true;
    }
    public static string Key(AssemblyPart[] parts)=>"build-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(parts)))).ToLowerInvariant();
    public static bool Same(AssemblyPart[]? a,AssemblyPart[]? b)=>a==null?b==null:b!=null&&a.SequenceEqual(b);
}
