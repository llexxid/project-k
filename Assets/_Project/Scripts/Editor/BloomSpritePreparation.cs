using System;
using static System.Math;
#if UNITY_EDITOR
using UnityEngine;
#endif

// Editor-only pixel art. All poses use a common 32 pixels per world unit grid.
// y is positive upward from each sprite's anchor. No procedural work runs in combat.
internal static class BloomSpritePreparation
{
    const double Turn = 2 * PI;
    internal sealed class Sheet
    {
        public readonly string Name;
        public readonly int Width, Height, Anchor, Count, Columns;
        public readonly float Fps;
        public readonly bool Loop;
        readonly Action<Frame, double> _pose;
        public Sheet(string name, int w, int h, int anchor, int count, int columns,
            float fps, bool loop, Action<Frame, double> pose)
        {
            Name = name; Width = w; Height = h; Anchor = anchor; Count = count;
            Columns = columns; Fps = fps; Loop = loop; _pose = pose;
        }

        public uint[] Draw()
        {
            var pixels = new uint[Width * Height * Count];
            for (int i = 0; i < Count; i++)
                _pose(new Frame(this, pixels, i), (double)i / Count);
            return pixels;
        }
    }

    public static readonly Sheet
        Circle = new Sheet("DawnCircle", 176, 112, 56, 14, 7, 20, true, Sunrise),
        Wings = new Sheet("DawnWings", 128, 120, 12, 14, 7, 20, true, Seraph),
        Rays = new Sheet("DawnRays", 144, 120, 20, 28, 7, 20, true, Benediction),
        Heal = new Sheet("DawnPulse", 56, 44, 14, 10, 5, 24, false, Pulse);

    internal static readonly Sheet[] Sheets = { Circle, Wings, Rays, Heal };


    static readonly Sheet
        DawnIcon = new Sheet("Sanctuary_Bloom", 48, 48, 24, 1, 1, 1, false, (f,t) => Emblem(f));

#if UNITY_EDITOR
    public static void Prepare()
    {
        foreach (var sheet in Sheets)
        {
            Write(sheet, RefinedMageSpritePreparation.Folder + sheet.Name + ".png");
            RefinedMageSpritePreparation.PrepareSheet(sheet.Name, sheet.Width, sheet.Height, sheet.Count,
                sheet.Columns, (float)sheet.Anchor / sheet.Height);
        }
    }

    public static bool WriteIcon(string key, string target)
    {
        if (key != "Sanctuary") return false;
        Write(DawnIcon, target);
        return true;
    }

    static void Write(Sheet sheet, string path)
    {
        var texture = new Texture2D(sheet.Width * sheet.Columns, sheet.Height * sheet.Count / sheet.Columns,
            TextureFormat.RGBA32, false);
        try
        {
            var data = sheet.Draw();
            var colors = new Color32[data.Length];
            for (int i = 0; i < data.Length; i++)
            {
                uint c = data[i];
                colors[i] = new Color32((byte)(c >> 16), (byte)(c >> 8), (byte)c, (byte)(c >> 24));
            }
            texture.SetPixels32(colors);
            texture.Apply(false);
            MageSkillAssetPreparation.WriteAtomically(path, texture.EncodeToPNG());
        }
        finally { UnityEngine.Object.DestroyImmediate(texture); }
    }
#endif

    // Sample the same upstroke, then restore the halo at icon resolution.
    static void Emblem(Frame f)
    {
        var pose = Wings;
        var stamp = new Sheet(pose.Name, pose.Width, pose.Height, pose.Anchor, 1, 1, 1, false,
            (frame,t) => Seraph(frame,1/14d));
        var data = stamp.Draw();
        for(int y=-24;y<24;y++)
        for(int x=-24;x<24;x++)
        {
            int i = pose.Width/2 + Pixel(x*2.1);
            int j = pose.Anchor + Pixel(49+(y+2)*2.1);
            if(i<1 || i>=pose.Width-1 || j<1 || j>=pose.Height-1) continue;
            int count = 0, light = 0;
            for(int dy=-1;dy<=1;dy++)
            for(int dx=-1;dx<=1;dx++)
            {
                uint c = data[(j+dy)*pose.Width+i+dx];
                if(c<0xff000000) continue;
                count++;
                light += (int)((c>>8)&255);
            }
            if(count<4) continue;
            int l = light/count;
            f.Dot(x,y,Dawn[l<180?0:l<219?1:l<235?2:l<245?3:l<252?5:6]);
        }
        {
            f.Arc(0,-14,16,5,0,Turn,Gold);
            f.Arc(0,-14,15,4,0,Turn,Cream);
            f.Arc(0,-14,10,2,0,Turn,Mint);
            f.Arc(0,3,6,6,0,Turn,Gold);
            f.Arc(0,3,5,5,0,Turn,Cream);
            f.Oval(0,-2,3,3,Gold);
            f.Oval(0,-2,2,2,White);
            for(int s=-1;s<=1;s+=2)
            {
                Brush(f,(s*19,-3),(s*17,-7),(s*13,-7),1.5,White);
                f.Dot(s*16,-7,Dawn[1]);
            }
        }
    }
    static double Frac(double x) => x - Floor(x);
    static double Ease(double t) => t * (2 - t);
    static int Pixel(double x) => (int)Floor(x + .5);
    static uint Fade(uint c, double amount) => (c & 0xffffff) | (uint)Pixel((c >> 24) * Min(1, Max(0, amount))) << 24;

    internal sealed class Frame
    {
        readonly uint[] _pixels;
        readonly int _w, _h, _y, _offset, _stride;
        public Frame(Sheet s, uint[] pixels, int i)
        {
            _pixels = pixels; _w = s.Width; _h = s.Height; _y = s.Anchor;
            _stride = _w * s.Columns;
            _offset = i % s.Columns * _w + (s.Count/s.Columns - 1 - i/s.Columns) * _h * _stride;
        }

        public void Dot(double x, double y, uint color)
        {
            int u = Pixel(x) + _w/2, v = Pixel(y) + _y;
            if (u >= 0 && u < _w && v >= 0 && v < _h && color >= 0x1000000)
                _pixels[_offset + u + v * _stride] = color;
        }

        public void Oval(double x, double y, double rx, double ry, uint color)
        {
            if (rx < .6 && ry < .6) { Dot(x,y,color); return; }
            for (int j = Pixel(y - ry); j <= Pixel(y + ry); j++)
            {
                double dy = (j - y) / Max(.5, ry);
                double dx = rx * Sqrt(Max(0, 1 - dy*dy));
                for (int i = Pixel(x - dx); i <= Pixel(x + dx); i++) Dot(i,j,color);
            }
        }

        public void Line(double x, double y, double x2, double y2, uint color, double r = 0)
        {
            int n = Max(1,(int)Ceiling(Max(Abs(x2-x),Abs(y2-y))));
            for (int i = 0; i <= n; i++)
                Oval(x + (x2-x)*i/n, y + (y2-y)*i/n, r, r, color);
        }

        public void Arc(double x, double y, double rx, double ry, double start, double length, uint color, double tilt = 0)
        {
            int n = 1 + Pixel(Abs(length) * Max(rx,ry) * 1.5);
            for (int i=0; i<=n; i++)
            {
                double a = start+length*i/n;
                Dot(x+rx*Cos(a), y+ry*Sin(a)+tilt*Cos(a), color);
            }
        }

        public void Star(double x, double y, int r, uint color)
        {
            Line(x-r,y,x+r,y,color);
            Line(x,y-r-1,x,y+r+1,color);
            if (r >= 3) Oval(x,y,1.2,1.5,color);
        }
    }


    readonly struct V
    {
        public readonly double X, Y;
        public V(double x, double y) { X = x; Y = y; }
        public static implicit operator V((double x, double y) p) => new V(p.x, p.y);
        public static V operator +(V a, V b) => (a.X+b.X,a.Y+b.Y);
        public static V operator -(V a, V b) => (a.X-b.X,a.Y-b.Y);
        public static V operator *(V a, double k) => (a.X*k,a.Y*k);
        public V Offset(double x, double y) => (X+x,Y+y);
    }
    static V Between(V a,V b,double t) => a + (b-a)*t;

    // Wing stations, in order: elbow, wrist, long finger, outer fan, inner fan, secondaries.
    // During recovery the fingers trail below the wrist before spreading for the downstroke.
    // The sanctuary wings cup the light as they return, holding the long tips aloft.
    static readonly V[,] Vigil =
    {
        { (13, 3),(26,  5),(64, 19),(52,-10),(32,-19),(14,-13) },
        { (12, 0),(23, -4),(62, -8),(45,-24),(27,-25),(11,-15) },
        { (11, 2),(22, -3),(52,-18),(39,-27),(24,-23),(10,-14) },
        { (10, 8),(20,  9),(54,  4),(43,-12),(25,-15),(11,-10) },
        { (11,12),(23, 24),(54, 30),(46,  7),(30, -4),(12, -8) },
        { (10,11),(18, 26),(39, 54),(41, 27),(31,  5),(13, -6) },
        { (14, 8),(24, 23),(54, 47),(48, 19),(32,  0),(14, -8) },
        { (14, 5),(28, 15),(63, 32),(53,  3),(33,-10),(15,-10) }
    };
    static V Station(V[,] pose,int joint, double t)
    {
        double k = Frac(t)*8;
        int i = (int)k;
        double u = k-i;
        V a = pose[(i+7)%8,joint], b = pose[i,joint], c = pose[(i+1)%8,joint], d = pose[(i+2)%8,joint];
        V m = (c-a)*.5, n = (d-b)*.5;
        return Between(b,c,u*u*(3-2*u)) + (m*(1-u) - n*u)*(u*(1-u));
    }

    static void Brush(Frame f, V a, V b, V end, double width, uint color)
    {
        int n = Max(5,Pixel((Abs(a.X-b.X)+Abs(a.Y-b.Y)+Abs(b.X-end.X)+Abs(b.Y-end.Y))*1.5));
        for(int i=0;i<=n;i++)
        {
            double u = (double)i/n;
            V q = Between(Between(a,b,u),Between(b,end,u),u);
            double r = Max(.6,width*(.55+2.9*u)*(1-u));
            Disc(f,q,r,color);
        }
    }

    static void Disc(Frame f,V p,double r,uint color)
    {
        for(int j=(int)Ceiling(p.Y-r);j<=p.Y+r;j++)
        {
            double dy = p.Y-j, dx = Sqrt(Max(0,r*r-dy*dy));
            for(int x=(int)Ceiling(p.X-dx);x<=p.X+dx;x++) f.Dot(x,j,color);
        }
    }

    // Each row of feathers overlaps the barb below it. Keep contrast on the underside.
    static readonly uint[] Dawn =
        { 0xff688a94, 0xff8bbdb5, 0xffb5e1ce, 0xffe2f5d8, 0xfffff1be, 0xfffff9dc, 0xffffffff };

    static void Wing(Frame f, double t, V start, int side, uint[] p)
    {
        double sx = side*.88, sy = .66;
        V Space(V q) => start.Offset(q.X*sx, q.Y*sy + q.X*.14);
        V Joint(int index) => Station(Vigil, index, t);
        V root = Space((0,0)), elbow = Space(Joint(0)), wrist = Space(Joint(1));
        V tip = Joint(2), mid = Joint(3), inner = Joint(4), cover = Joint(5);
        V tip1 = Space(tip);
        double w = Abs(sx);
        void Tuft(V a,V b,V e,double r,int tone)
        {
            Brush(f,a,b,e,r*w,p[tone]);
        }
        for(int j=8;j>=0;j--)
        {
            double z = j/8d;
            V point = j<3 ? Between(tip,mid,j/3d) : j<5 ? Between(mid,inner,(j-3)*.5) : Between(inner,cover,(j-5)/3d);
            if (j>0 && j<3) point = point.Offset(3,-1.5);
            V e = Space(point);
            V a = j<5 ? Between(wrist,elbow,j*.13) : Between(elbow,root,(j-5)*.25);
            V b = Between(a,e,.61).Offset(side*(1-z),-6+z*3);
            double r = (j==0 ? 4.7 : 5.3) - z*.65;
            Tuft(a,b,e,r,0);
            V d = e.Offset(-side,1.1);
            Tuft(a,b,d,r-.85,1);
            Tuft(a,b.Offset(.6*side,1),d,r-1.7,3);
            Tuft(a,b.Offset(1.4*side,1.7),d,r-2.8,6);
        }
        // The underwing coverts break the contour of the long primaries.
        for(int j=6;j>=0;j--)
        {
            double z = j/6d;
            V end = j<3 ? Between(tip,mid,j*.35) : j<5 ? Between(mid,inner,(j-3)*.5) : Between(inner,cover,j-5);
            V a = j<4 ? Between(wrist,elbow,j*.17) : Between(elbow,root,(j-4)*.4);
            V b = Between(a,Space(end),.3).Offset(side,-4);
            V e = Between(a,Space(end),.66).Offset(side,-1);
            Tuft(a,b,e,4.8-z,2);
            Tuft(a,b.Offset(0,1),e.Offset(0,1),4-z,5);
            Tuft(a,b.Offset(0,2),e.Offset(-side*2,2),2.4-z,6);
        }
        // Muscular leading edge from shoulder to wrist.
        V hand = Between(wrist,tip1,.56).Offset(0,-1);
        for(int k=0;k<4;k++)
        {
            int tone = k==0 ? 0 : k==1 ? 5 : 6;
            double r = 5.3-k*1.55;
            Tuft(root,elbow.Offset(0,2),wrist,r,tone);
            Tuft(elbow,wrist.Offset(0,3),hand,r*.86,tone);
        }
        for (int j=0;j<4;j++)
        {
            V a = Between(elbow,wrist,.84-j*.39);
            V end = Between(a,Space(Between(mid,cover,.32+j*.21)),.44).Offset(side*2,-2.6);
            V b = Between(a,end,.5).Offset(-side*2,-2.4);
            Tuft(a,b,end,3.7,2);
            Tuft(a,b.Offset(0,1),end.Offset(0,1),3.1,5);
            Tuft(a,b.Offset(0,2),end.Offset(0,2),1.7,6);
        }
    }
    static void Seraph(Frame f,double t)
    {
        t -= 6/14d;
        double y = Pixel(49+1.7*Sin(Turn*t));
        double flash = Pow(Max(0,Cos(Turn*t)),6);
        double ring = y+8;
        Glow(f,0,ring,27,27,0xffffc646,.5+.32*flash);
        for(int j=-17;j<=17;j++)
        for(int i=-17;i<=17;i++)
        {
            double r = Sqrt(i*i+j*j);
            if (r>=13 && r<=16.5)
                f.Dot(i,ring+j,r>15.7 ? 0xaadd843e : r>14.5 ? 0xffffd45d : r>13.6 ? White : 0xcfffb348);
        }
        for(int s=-1;s<=1;s+=2)
            Wing(f,t,(s*5,y),s,Dawn);
        f.Oval(0,y,7,7,0xffcf7c38);
        f.Oval(0,y,6,6,Gold);
        f.Oval(0,y,5,5,Cream);
        f.Oval(0,y,3+flash,3+flash,White);
    }

    static void Glow(Frame f,double x,double y,double rx,double ry,uint color,double alpha)
    {
        for (int j=Pixel(-ry);j<=ry;j++)
        for (int i=Pixel(-rx);i<=rx;i++)
        {
            double d = 1 - Sqrt(i*i/(rx*rx)+j*j/(ry*ry));
            if (d>0) f.Dot(x+i,y+j,Fade(color,alpha*d*d));
        }
    }

    const uint Cream = 0xfffff2a0, White = 0xffffffe5;
    const uint Gold = 0xffffcc60, Fern = 0xff2b997e, Mint = 0xff69e9b0, Frost = 0xffc0ffe0;

    static void Sunrise(Frame f,double t)
    {
        double pulse = Frac(t-6/14d), r = 7+74*Ease(pulse);
        f.Oval(0,0,82,47,0x242bb581);
        f.Arc(0,0,82,47,0,Turn,Fern);
        f.Arc(0,0,81,46,0,Turn,Mint);
        f.Arc(0,0,75,42,0,Turn,0xaff6cb66);
        f.Arc(0,0,r,r*.55,0,Turn,Fade(White,1-pulse*.9));
        f.Arc(0,0,r-2,r*.55-1,0,Turn,Fade(Mint,1-pulse));
        for(int j=0;j<12;j++)
        {
            double a = j*Turn/12;
            f.Arc(0,0,84,49,a+.08,.35,Gold);
            f.Star(78*Cos(a),44*Sin(a),j%3==0?2:1,White);
        }
    }

    // Two beats give each shed feather enough time to drift all the way down.
    static void Benediction(Frame f,double t)
    {
        for(int j=0;j<8;j++)
        {
            double u = Frac(t+.618*j), phase = Turn*u*1.5+j;
            double fade = Min(1,Min(u,1-u)*6);
            int side = j%2==0 ? 1 : -1;
            double x = side*(18+7*(j%4)+9*u)+6*Sin(phase);
            double y = 62-61*u+3*Cos(phase);
            V tip = (x+4*Cos(phase),y+3.5*Sin(phase));
            V root = (x-4*Cos(phase),y-3.5*Sin(phase));
            V bend = (x+2*Sin(phase),y-3);
            Brush(f,root,bend,tip,2.1,Fade(Dawn[1],fade));
            Brush(f,root,bend.Offset(0,1),tip,1.6,Fade(White,fade));
            f.Line(root.X,root.Y,root.X-1.8*Cos(phase),root.Y-1.8*Sin(phase),Fade(Cream,fade));
        }
    }

    static void Pulse(Frame f,double t)
    {
        double r = 7+17*Ease(t), a = Min(1,(1-t)*1.6);
        f.Arc(0,0,r,r*.42,0,Turn,Fade(Mint,a));
        f.Arc(0,1,r-1,r*.42,0,Turn,Fade(Cream,a));
        for(int s=-1;s<=1;s+=2)
        {
            double x = s*(10+10*t), y = 3+16*Ease(t);
            f.Star(x,y,2,Fade(White,a));
            Brush(f,(s*5,0),(s*16,1),(s*21,6+5*t),2*(1-t),Fade(Gold,a));
        }
    }
}
