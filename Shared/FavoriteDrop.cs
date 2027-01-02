namespace Quartermaster;

public enum ItemDropTarget { None, Favorites, Stash }
public enum FavoriteAddResult { Added, AlreadySaved, LimitReached }

public static class FavoriteDrop
{
    // Match the visible Favorites sidebar row exactly. Coordinates are in the
    // unscaled overlay's local top-left space, not Unity screen coordinates.
    public const float X=14, Y=128, Width=116, Height=36;
    public const int Limit=1000;
    public static bool Hit(float mouseX,float mouseY,float windowX,float windowY,float scale)
    {
        if(!float.IsFinite(scale)||scale<=0)return false;
        float x=(mouseX-windowX)/scale,y=(mouseY-windowY)/scale;
        return x>=X&&x<X+Width&&y>=Y&&y<Y+Height;
    }
    public static bool HitPage(float mouseX,float mouseY,float windowX,float windowY,float scale)
    {
        if(!float.IsFinite(scale)||scale<=0)return false;
        float x=(mouseX-windowX)/scale,y=(mouseY-windowY)/scale;
        return x>=160&&x<848&&y>=177&&y<486;
    }
    public static ItemDropTarget Target(bool dragging,bool eligible,bool favoriteHit,bool insideWindow)
        => !dragging?ItemDropTarget.None
        : eligible&&favoriteHit?ItemDropTarget.Favorites
        : !insideWindow?ItemDropTarget.Stash:ItemDropTarget.None;
    public static FavoriteAddResult Add(HashSet<string> favorites,string id)
    {
        if(favorites.Contains(id))return FavoriteAddResult.AlreadySaved;
        if(favorites.Count>=Limit)return FavoriteAddResult.LimitReached;
        favorites.Add(id);
        return FavoriteAddResult.Added;
    }
}
