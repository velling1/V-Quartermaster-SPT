namespace Quartermaster;

/// <summary>Plan placements in a cloned occupancy map. Never mutate the input.</summary>
public static class StashPlacement
{
    public readonly record struct Size(int Width,int Height);
    public readonly record struct Slot(int X,int Y,bool Rotate);
    public static bool Fits(int[,] map, Size size, Slot slot)
    {
        int w=slot.Rotate?size.Height:size.Width, h=slot.Rotate?size.Width:size.Height;
        if(w<=0||h<=0||slot.X<0||slot.Y<0||w>map.GetLength(1)||h>map.GetLength(0)
            ||slot.X>map.GetLength(1)-w||slot.Y>map.GetLength(0)-h) return false;
        for(int y=slot.Y;y<slot.Y+h;y++)
            for(int x=slot.X;x<slot.X+w;x++)
                if(map[y,x]!=0)return false;
        return true;
    }
    private static void Occupy(int[,] map, Size size, Slot slot)
    {
        int w=slot.Rotate?size.Height:size.Width, h=slot.Rotate?size.Width:size.Height;
        for(int y=slot.Y;y<slot.Y+h;y++)
            for(int x=slot.X;x<slot.X+w;x++)map[y,x]=1;
    }
    public static Slot[]? Plan(int[,] original,IReadOnlyList<Size> sizes,Slot? first)
    {
        if(sizes.Count==0)return null;
        var map=(int[,])original.Clone();
        var result=new Slot[sizes.Count];
        for(int i=0;i<sizes.Count;i++)
        {
            var size=sizes[i];
            Slot? chosen=i==0?first:null;
            if(chosen is not null)
            {
                if(!Fits(map,size,chosen.Value)) return null;
            }
            else
            {
                for(int y=0;y<map.GetLength(0)&&chosen is null;y++)
                    for(int x=0;x<map.GetLength(1)&&chosen is null;x++)
                    {
                        var unrotated=new Slot(x,y,false);
                        var rotated=new Slot(x,y,true);
                        if(Fits(map,size,unrotated))chosen=unrotated;
                        else if(size.Height!=size.Width&&Fits(map,size,rotated))chosen=rotated;
                    }
                if(chosen is null)return null;
            }
            result[i]=chosen.Value;
            Occupy(map,size,chosen.Value);
        }
        return result;
    }
}
