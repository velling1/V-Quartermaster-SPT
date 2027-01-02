namespace Quartermaster;

// Slot.Name is a display/grouping name in the game. Slot.ID is the actual
// inventory container key (e.g. mod_mount_001). Older favorites saved Name.
public static class SlotIdentity
{
    public static bool Exact(string? id,string? saved)=>
        string.Equals(id,saved,StringComparison.OrdinalIgnoreCase);

    public static bool NumberedAlias(string? id,string? saved)
    {
        if(string.IsNullOrEmpty(id)||string.IsNullOrEmpty(saved))return false;
        // Never reinterpret a precise numbered ID as another position.
        int last=saved.LastIndexOf('_');
        if(last>=0&&Digits(saved.AsSpan(last+1)))return false;
        return id.Length>saved.Length+1&&id.StartsWith(saved,StringComparison.OrdinalIgnoreCase)
            &&id[saved.Length]=='_'&&Digits(id.AsSpan(saved.Length+1));
    }

    private static bool Digits(ReadOnlySpan<char> value)
    {
        if(value.IsEmpty)return false;
        foreach(char c in value)if(c<'0'||c>'9')return false;
        return true;
    }
}
