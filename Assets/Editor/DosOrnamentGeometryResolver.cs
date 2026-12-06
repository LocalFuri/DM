using System;
using System.Collections.Generic;
using System.IO;

// Ordinary unshifted PC DOS X720 wall ornaments only. No calibrated or legacy fallback.
internal sealed class DosOrnamentGeometryResolver
{
    private static readonly int[] Sets = {
        7,1,1,1,0,0,0,8,0,8,0,2,2,0,0,
        0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,
        0,0,0,2,2,1,1,1,1,1,4,4,4,5,0,
        0,1,0,0,0,2,0,0,0,0,2,6,6,6,6
    }; // Original G0194 data, transcribed in the verified Python prototype.
    private static readonly string[] Views = {
        "D3 far-left right", "D3 far-right left", "D3 left right", "D3 right left",
        "D3 left front", "D3 center front", "D3 right front", "D2 left right",
        "D2 right left", "D2 left front", "D2 center front", "D2 right front",
        "D1 left right", "D1 right left", "D1 center front"
    };
    private struct Record { public int Kind, Parent, A, B; }
    private readonly Dictionary<int, Record> records;
    private readonly int[] widths = new int[713], heights = new int[713];
    private static int U16(byte[] b, int p) { return b[p] | (b[p+1] << 8); }
    private static int S16(byte[] b, int p) { return unchecked((short)U16(b,p)); }
    // Project-owned extraction: original dimensions and raw resource 696, not resolved rectangles.
    public static string ProjectDataPath(string assetsPath)
    {
        return Path.Combine(assetsPath, "Editor", "DosOrnamentGeometry.bytes");
    }
    public DosOrnamentGeometryResolver(byte[] b)
    {
        const int p = 8 + 4*713;
        const int count = 1133;
        if (b == null || b.Length != p + 96 + count*8 ||
            b[0]!='D' || b[1]!='O' || b[2]!='G' || b[3]!='1' || U16(b,4)!=713 || U16(b,6)!=0)
            throw new InvalidDataException("Unsupported or truncated DOS geometry asset");
        for (int i=0;i<713;i++) { widths[i]=U16(b,8+4*i); heights[i]=U16(b,10+4*i); }
        if (U16(b,p)!=0xfc0d || U16(b,p+2)!=23)
            throw new InvalidDataException("Invalid resource 696 header");
        int total=0;
        for(int i=0;i<23;i++)
        {
            int a=U16(b,p+4+4*i), z=U16(b,p+6+4*i);
            if(z<a) throw new InvalidDataException("Invalid layout range");
            total+=z-a+1;
        }
        if(total!=count) throw new InvalidDataException("Invalid layout record count");
        records=new Dictionary<int,Record>(); int q=p+96;
        for(int i=0;i<23;i++) for(int j=U16(b,p+4+4*i);j<=U16(b,p+6+4*i);j++)
        {
            if(records.ContainsKey(j)) throw new InvalidDataException("Duplicate layout index");
            records.Add(j,new Record{Kind=S16(b,q),Parent=S16(b,q+2),A=S16(b,q+4),B=S16(b,q+6)}); q+=8;
        }
    }
    public sealed class Result
    {
        public int Type, CoordinateSet, View, Zone, Graphic, NativeWidth, NativeHeight, ScaleX, ScaleY;
        public string ViewName, PaletteGroup;
        public bool Mirrored;
        public int X,Y,Width,Height,ClippedWidth,ClippedHeight;
        public int? ClippedX,ClippedY,SourceX,SourceY;
    }
    private static int Scaled(int d,int s) { return ((d*s)+(s>>1))>>5; }
    private static void Anchor(int kind,int w,int h,ref int x,ref int y)
    {
        if(kind<0 || kind>8) throw new NotSupportedException("Unsupported DOS anchor "+kind);
        if(kind==0 || kind==5 || kind==7) x-=(w+1)>>1;
        else if(kind==2 || kind==3 || kind==6) x-=w-1;
        if(kind==0 || kind==6 || kind==8) y-=(h+1)>>1;
        else if(kind==3 || kind==4 || kind==7) y-=h-1;
    }
    public Result Resolve(int type,int view)
    {
        return Resolve(type, view, 0, 0);
    }
    // Calibration is an explicit screen-space translation before original DOS clipping.
    public Result Resolve(int type,int view,int dx,int dy)
    {
        if(type<0 || type>=Sets.Length) throw new ArgumentOutOfRangeException(nameof(type));
        if(view<0 || view>=15) throw new ArgumentOutOfRangeException(nameof(view));
        var r=new Result{Type=type,CoordinateSet=Sets[type],View=view,ViewName=Views[view]};
        r.Zone=1004+15*r.CoordinateSet+view;
        r.Mirrored=view==1 || view==3 || view==8 || view==13;
        bool front=view>=4 && view!=7 && view!=8 && view!=12 && view!=13;
        r.Graphic=259+2*type+(front?1:0);
        r.NativeWidth=widths[r.Graphic]; r.NativeHeight=heights[r.Graphic];
        r.ScaleX=view<=1?30:view<=6?14:view<=11?21:32;
        r.ScaleY=view<=6?14:view<=11?21:32;
        r.PaletteGroup=view<=1?"D3 special":view<=6?"D3":view<=11?"D2":"native";
        r.Width=Scaled(r.NativeWidth,r.ScaleX); r.Height=Scaled(r.NativeHeight,r.ScaleY);
        if(r.Width<=0 || r.Height<=0) throw new InvalidDataException("Invalid scaled dimensions");
        ResolveZone(r,0,0,dx,dy);
        return r;
    }
    // FIRES G2030/G2028/G0217/G0223; native floor objects use resource 696.
    private static readonly int[] ObjectScales = {27,21,18,14,12};
    private static readonly int[,] ObjectPilePairs = {{2,5},{0,6},{5,7},{3,0},{7,1},{1,2},{6,3},{3,3},{5,5},{2,6},{7,7},{1,0},{3,1},{6,2},{1,3},{5,3}};
    private static readonly int[,] ObjectShifts = {{0,1,2,3,0,-3,-2,-1},{0,1,1,2,0,-2,-1,-1},{0,1,1,1,0,-1,-1,-1}};

    public Result ResolveFloor(int graphic,int depth,int lane,int cell,int absoluteCell,int pileOrder,bool flipOnRight,int dx=0,int dy=0)
    {
        if(graphic<0 || graphic>=widths.Length || cell<0 || cell>3 || absoluteCell<0 || absoluteCell>3 || pileOrder<0)
            throw new ArgumentOutOfRangeException("floor object arguments");
        int square=-1;
        if(depth==0 && lane==0 && cell<2) square=11;
        else if(depth==1 && lane>=-1 && lane<=1) square=lane==0?8:lane<0?9:10;
        else if(depth==2 && lane>=-1 && lane<=1) square=lane==0?5:lane<0?6:7;
        else if(depth==3 && cell>=2 && lane>=-2 && lane<=2) square=lane==0?0:lane==-1?1:lane==1?2:lane==-2?3:4;
        if(square<0) return null;
        int idx=depth==0?-1:depth*2-1-(cell>>1), set=(idx+1)>>1;
        int scale=idx<0?32:ObjectScales[idx];
        int pile=(((absoluteCell&1)<<3)+pileOrder)&15;
        var r=new Result{Graphic=graphic,Zone=2500+4*square+cell,NativeWidth=widths[graphic],NativeHeight=heights[graphic],ScaleX=scale,ScaleY=scale,PaletteGroup=set==0?"native":set==1?"D2":"D3",Mirrored=flipOnRight&&(lane>=1||(lane==0&&(cell==1||cell==2)))};
        r.Width=idx<0?r.NativeWidth:Scaled(r.NativeWidth,scale);
        r.Height=idx<0?r.NativeHeight:Scaled(r.NativeHeight,scale);
        if(r.Width<=0 || r.Height<=0) throw new InvalidDataException("Invalid floor bitmap dimensions");
        ResolveZone(r,ObjectShifts[set,ObjectPilePairs[pile,0]],ObjectShifts[set,ObjectPilePairs[pile,1]],dx,dy);
        return r;
    }
    public static bool IsAlcoveItemView(int depth, int lane)
    {
        return (depth == 1 && lane == 0) || (depth >= 2 && depth <= 3 && lane >= -1 && lane <= 1);
    }

    public Result ResolveAlcoveItem(int graphic, int coordinateSet, bool hasAlcoveImage, bool flipOnRight,
        int depth, int lane, int absoluteCell, int pileOrder)
    {
        if (!IsAlcoveItemView(depth, lane)) return null;
        if (coordinateSet < 0 || coordinateSet > 2 || absoluteCell < 0 || absoluteCell > 3 || pileOrder < 0)
            throw new ArgumentOutOfRangeException("alcove object arguments");
        // G2029: D3 C/L/R = 0/1/2, D2 C/L/R = 3/4/5, D1 C = 6.
        int view = 3 * (3 - depth) + (lane == 0 ? 0 : lane < 0 ? 1 : 2);
        int scaleIndex = depth * 2 - 2;
        int scale = ObjectScales[scaleIndex];
        int set = (scaleIndex + 1) >> 1;
        bool useAlcoveImage = lane == 0 && hasAlcoveImage;
        if (useAlcoveImage) graphic++;
        int pile = 2 + ((((absoluteCell & 1) << 3) + pileOrder % 12) % 12);
        var result = new Result
        {
            Graphic = graphic, CoordinateSet = coordinateSet, View = view, Zone = 2548 + 7 * coordinateSet + view,
            NativeWidth = widths[graphic], NativeHeight = heights[graphic],
            Width = Scaled(widths[graphic], scale), Height = Scaled(heights[graphic], scale),
            ScaleX = scale, ScaleY = scale, PaletteGroup = set == 0 ? "native" : set == 1 ? "D2" : "D3",
            Mirrored = flipOnRight && !useAlcoveImage && lane > 0
        };
        ResolveZone(result, ObjectShifts[set, ObjectPilePairs[pile, 0]],
            ObjectShifts[set, ObjectPilePairs[pile, 1]], 0, 0);
        return result;
    }

    private void ResolveZone(Result r,int shiftX,int shiftY,int dx,int dy)
    {
        Record child=records[r.Zone]; int kind=child.Kind;
        if(kind<0 || kind>8) throw new NotSupportedException("Unsupported child kind "+kind);
        int x=child.A+shiftX,y=child.B+shiftY,cl=0,ct=0,cw=20000,ch=20000;
        var seen=new HashSet<int>{r.Zone};
        while(child.Parent!=0)
        {
            if(!seen.Add(child.Parent)) throw new InvalidDataException("Layout parent cycle");
            Record parent=records[child.Parent];
            if(parent.Kind==1){ x+=parent.A;y+=parent.B;cl+=parent.A;ct+=parent.B; }
            else if(parent.Kind==9)
            {
                int px=child.A,py=child.B; Anchor(child.Kind,parent.A,parent.B,ref px,ref py);
                int l=Math.Max(cl,px),t=Math.Max(ct,py),right=Math.Min(cl+cw,px+parent.A),bottom=Math.Min(ct+ch,py+parent.B);
                cl=l;ct=t;cw=right-l;ch=bottom-t;
            }
            else throw new NotSupportedException("Unsupported parent kind "+parent.Kind);
            child=parent;
        }
        Anchor(kind,r.Width,r.Height,ref x,ref y);
        x=checked(x+dx); y=checked(y+dy); r.X=x;r.Y=y;
        int left=Math.Max(x,cl),top=Math.Max(y,ct),rr=Math.Min(x+r.Width,cl+cw),bb=Math.Min(y+r.Height,ct+ch);
        if(rr>left && bb>top){r.ClippedX=left;r.ClippedY=top;r.ClippedWidth=rr-left;r.ClippedHeight=bb-top;r.SourceX=left-x;r.SourceY=top-y;}

    }
}
