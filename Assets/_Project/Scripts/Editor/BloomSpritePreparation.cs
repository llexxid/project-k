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
        Pyre = new Sheet("PhoenixPyre", 120, 80, 32, 24, 6, 20, true, Fire),
        Bird = new Sheet("PhoenixWings", 144, 136, 8, 24, 6, 20, true, Phoenix),
        Flare = new Sheet("PhoenixBurst", 120, 80, 32, 10, 5, 24, false, FireBurst),
        Plumes = new Sheet("PhoenixPlumes", 128, 96, 32, 10, 5, 24, false, PlumeBurst),
        Circle = new Sheet("DawnCircle", 176, 112, 56, 14, 7, 20, true, Sunrise),
        Wings = new Sheet("DawnWings", 128, 120, 12, 14, 7, 20, true, Seraph),
        Rays = new Sheet("DawnRays", 144, 120, 20, 28, 7, 20, true, Benediction),
        Heal = new Sheet("DawnPulse", 56, 44, 14, 10, 5, 24, false, Pulse);

    internal static readonly Sheet[] Sheets = { Pyre, Bird, Flare, Plumes, Circle, Wings, Rays, Heal };


    static readonly Sheet
        FireIcon = new Sheet("FireTornado_Bloom", 48, 48, 24, 1, 1, 1, false, (f,t) => Emblem(f,true)),
        DawnIcon = new Sheet("Sanctuary_Bloom", 48, 48, 24, 1, 1, 1, false, (f,t) => Emblem(f,false));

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
        if (key != "FireTornado" && key != "Sanctuary") return false;
        Write(key == "FireTornado" ? FireIcon : DawnIcon, target);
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

    // Sample the same upstroke, then restore the beak, eye and halo at icon resolution.
    static void Emblem(Frame f,bool fire)
    {
        var pose = fire ? Bird : Wings;
        var stamp = new Sheet(pose.Name, pose.Width, pose.Height, pose.Anchor, 1, 1, 1, false,
            (frame,t) => { if(fire) Phoenix(frame,0); else Seraph(frame,1/14d); });
        var data = stamp.Draw();
        for(int y=-24;y<24;y++)
        for(int x=-24;x<24;x++)
        {
            if(fire) f.Dot(x,y,0xff151920);
            int i = pose.Width/2 + Pixel((x+(fire?-2:0))*(fire?2.55:2.1));
            int j = pose.Anchor + Pixel(fire ? 72+y*2.55 : 49+(y+2)*2.1);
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
            if(fire) f.Dot(x,y,Plumage[l<68?1:l<96?2:l<121?3:l<170?4:l<218?5:6]);
            else f.Dot(x,y,Dawn[l<180?0:l<219?1:l<235?2:l<245?3:l<252?5:6]);
        }
        if (fire)
        {
            f.Line(9,8,11,5,0xff151920);
            f.Line(9,7,11,4,0xff151920);
            f.Line(8,5,10,3,0xff151920);
            f.Line(3,7,7,8,Sun);
            f.Line(5,7,8,7,Plumage[1]);
            f.Line(6,6,8,6,Plumage[0]);
            f.Dot(7,6,Plumage[8]);
            f.Line(8,6,9,6,Amber);
            f.Dot(9,5,Plumage[2]);
            f.Line(-16,-6,-17,-4,Amber);
            f.Line(13,-10,14,-7,Sun);
            f.Line(5,-17,7,-14,Amber);
        }
        else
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
    static readonly V[,] Flight =
    {
        { (12, 4),(28,  2),(64,  6),(48,-17),(32,-21),(13,-14) },
        { (13, 2),(26, -6),(53,-24),(32,-32),(19,-27),( 9,-15) },
        { (11, 5),(21, -6),(36,-30),(23,-30),(12,-23),( 7,-11) },
        { (11,10),(21,  9),(43, -9),(33,-16),(18,-15),( 9,-10) },
        { (14,12),(25, 23),(55, 24),(45,  4),(26, -6),(13, -8) },
        { (12,10),(19, 25),(38, 54),(41, 27),(31,  5),(13, -5) },
        { (14, 9),(22, 23),(53, 52),(47, 23),(32,  4),(14, -5) },
        { (14, 7),(28, 14),(64, 31),(52,  2),(33, -9),(16,-11) }
    };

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
    static readonly uint[] FireNear =
        { 0xff891f39, 0xffc42a2c, 0xffee431b, 0xffff751c, 0xffffb62e, 0xffffea7d, 0xfffffbd1 };
    static readonly uint[] FireFar =
        { 0xff7d1d34, 0xffac2335, 0xffdc301e, 0xfff95714, 0xffff8b1b, 0xffffcc36, 0xffffeb8a };
    static readonly uint[] Dawn =
        { 0xff688a94, 0xff8bbdb5, 0xffb5e1ce, 0xffe2f5d8, 0xfffff1be, 0xfffff9dc, 0xffffffff };

    static void Wing(Frame f, double t, V start, int side, uint[] p)
    {
        bool dawn = p == Dawn, far = p == FireFar;
        double sx = side*(far ? .80 : dawn ? .88 : 1), sy = far ? .74 : dawn ? .66 : 1;
        V Space(V q) => start.Offset(q.X*sx, q.Y*sy + q.X*(far ? -.09 : dawn ? .14 : -.04));
        V Joint(int index) => Station(dawn ? Vigil : Flight, index, t);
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
            Tuft(a,b,d,r-.85,dawn?1:2);
            Tuft(a,b.Offset(.6*side,1),d,r-1.7,3);
            Tuft(a,b.Offset(1.4*side,1.7),d,r-2.8,dawn?6:4);
        }
        // The underwing coverts break the contour of the long primaries.
        for(int j=6;j>=0;j--)
        {
            double z = j/6d;
            V end = j<3 ? Between(tip,mid,j*.35) : j<5 ? Between(mid,inner,(j-3)*.5) : Between(inner,cover,j-5);
            V a = j<4 ? Between(wrist,elbow,j*.17) : Between(elbow,root,(j-4)*.4);
            V b = Between(a,Space(end),.3).Offset(side,-4);
            V e = Between(a,Space(end),.66).Offset(side,-1);
            Tuft(a,b,e,4.8-z,dawn?2:1);
            Tuft(a,b.Offset(0,1),e.Offset(0,1),4-z,dawn?5:4);
            Tuft(a,b.Offset(0,2),e.Offset(-side*2,2),2.4-z,dawn?6:5);
        }
        // Muscular leading edge from shoulder to wrist.
        V hand = Between(wrist,tip1,.56).Offset(0,-1);
        for(int k=0;k<4;k++)
        {
            int tone = dawn ? (k==0 ? 0 : k==1 ? 5 : 6) : (k==0 ? 1 : k+3);
            double r = 5.3-k*1.55;
            Tuft(root,elbow.Offset(0,2),wrist,r,tone);
            Tuft(elbow,wrist.Offset(0,3),hand,r*.86,tone);
        }
        for (int j=0;j<4;j++)
        {
            V a = Between(elbow,wrist,.84-j*.39);
            V end = Between(a,Space(Between(mid,cover,.32+j*.21)),.44).Offset(side*2,-2.6);
            V b = Between(a,end,.5).Offset(-side*2,-2.4);
            Tuft(a,b,end,3.7,dawn?2:3);
            Tuft(a,b.Offset(0,1),end.Offset(0,1),3.1,dawn?5:4);
            Tuft(a,b.Offset(0,2),end.Offset(0,2),1.7,dawn?6:5);
        }
    }
    // Bill, cheek patch and eye stay on the same pixel grid even when the neck is flexed.
    static readonly string[] Head =
    {
        "     bbbbbbb",
        "   bddeeefffb",
        "  bdeffggggffb",
        "  cffggggggggfb",
        "   egggfffffffebbb",
        "    ffeccbbbbbbeeeb",
        "    eecbaggiaabfeeb",
        "    eecbaiaabbeeeddb",
        "   ddecbbabbedbaabdb",
        "  deefeeddfggfa  bab",
        "   efgggggggfbb   b",
        "  effgggggffb",
        "  ffggfffeb",
    };
    static readonly uint[] Plumage = { 0xff411634, 0xff821d37, 0xffbf2630, 0xfff44d1b,
        0xffffa820, 0xffffe656, 0xfffffcc7, 0xffffffff, 0xff6cfafa };

    static void Phoenix(Frame f,double t)
    {
        t -= 8/24d;
        double a = Turn*t;
        V chest = (0,71+4*Sin(a+.3)), rump = chest.Offset(-6,-8);
        Glow(f,0,chest.Y,50,42,0xffff6a15,.66);
        for(int i=0;i<16;i++)
        {
            double u = Frac(t*(1+i%2)+i*.618);
            double x = -8-44*Frac(i*.37)-10*u+2*Sin(2*Turn*u+i);
            double y = 24+u*(48+9*(i%4));
            f.Line(x,y,x-1,y+2,Fade(i%3==0 ? Sun : Amber,Sin(PI*u)));
        }
        V head = chest.Offset(12+2.6*Cos(a-.3),19-3.4*Cos(a-.5));
        Wing(f,t+.018,chest.Offset(9,-3),1,FireFar);

        // The three tail plumes trail the body. The curl reaches each tip a little later.
        for(int j=1;j>=-1;j--)
        for(int k=0;k<4;k++)
        {
            for(int i=0;i<140-k*6;i++)
            {
                double u = i/140d;
                double phase = a-6*u+.38*j;
                double x = -u*(23+18*u+4*j)+3*u*Sin(phase);
                double y = -u*(69-43*u-9*j)+4*u*Cos(phase);
                double r = (6.5 - Abs(j)*1.7 - k*1.36) * (1-u*u*u) * (.86+.16*Sin(phase*2));
                Disc(f,rump.Offset(x,y),Max(.58,r),Plumage[k==3?6:k+2]);
            }
        }

        // A dark back and hot breast turn the head towards the target.
        V neck = chest.Offset(2,12);
        Brush(f,head,neck,rump.Offset(-5,-8),10.2,Plumage[1]);
        Brush(f,head,neck,rump.Offset(-4,-7),9.4,Plumage[3]);
        Brush(f,chest.Offset(-2,6),chest.Offset(7,-10),rump.Offset(-2,-11),10,Plumage[1]);
        Brush(f,chest.Offset(-2,6),chest.Offset(6,-10),rump.Offset(-2,-9),9.4,Plumage[3]);
        Brush(f,head.Offset(-1,0),chest.Offset(4,12),rump.Offset(-2,-7),8.8,Plumage[4]);
        Brush(f,head.Offset(1,0),chest.Offset(6,10),rump.Offset(0,-6),6,Plumage[5]);
        Brush(f,head.Offset(1,-3),chest.Offset(13,2),rump.Offset(3,-6),5.3,Plumage[1]);
        Brush(f,head.Offset(1,-3),chest.Offset(12,1),rump.Offset(3,-6),5.1,Plumage[4]);
        Brush(f,head.Offset(1,-2),chest.Offset(9,2),rump.Offset(4,-5),4.4,Plumage[6]);
        Brush(f,head.Offset(0,-3),chest.Offset(4,4),chest.Offset(4,-4),3,Plumage[6]);
        Brush(f,head.Offset(-2,-4),chest.Offset(1,5),chest.Offset(2,-3),1.3,Plumage[5]);
        Wing(f,t,chest.Offset(-2,1),-1,FireNear);
        V shoulder = chest.Offset(-2,1);
        for(int k=0;k<3;k++)
        {
            V b = shoulder.Offset(-2,-4);
            V e = shoulder.Offset(-12,-7);
            Brush(f,shoulder,b,e,5-k*1.7,Plumage[k+3]);
            Brush(f,shoulder.Offset(0,3),b.Offset(1,3),e.Offset(-3,6),4.7-k*1.55,Plumage[k+3]);
        }
        // Forked flame crest sweeps behind the head.
        for(int j=0;j<3;j++)
        {
            V root = head.Offset(-2,2-1.3*j);
            V bend = root.Offset(-14+1.5*j,-2-j*1.5);
            V end = root.Offset(-21+1.8*j+2*Cos(a),13-j*6+3*Sin(a-.73*j));
            Brush(f,root,bend,end,4.1-j*.6,Plumage[1]);
            Brush(f,root,bend,end.Offset(.7,0),3.4-j*.6,Plumage[3]);
            Brush(f,root,bend.Offset(0,1),end.Offset(2,-1),2.1-j*.4,Plumage[j==0?5:4]);
        }
        for(int j=0;j<Head.Length;j++)
        for(int i=0;i<Head[j].Length;i++)
            if(Head[j][i]!=' ') f.Dot(head.X+i-9,head.Y+6-j,Plumage[Head[j][i]-'a']);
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

    const uint Coral = 0xffef4827, Amber = 0xffff8825, Sun = 0xffffcc41, Cream = 0xfffff2a0, White = 0xffffffe5;
    const uint Gold = 0xffffcc60, Fern = 0xff2b997e, Mint = 0xff69e9b0, Frost = 0xffc0ffe0;

    static void Fire(Frame f,double t)
    {
        t -= 8/24d;
        f.Oval(0,0,54,26,0x26b3271f);
        f.Arc(0,0,54,26,0,Turn,0x97f66520);
        for(int j=0;j<5;j++)
        {
            double p = j*Turn/5+t*Turn;
            f.Arc(0,0,53,25,p,.72,0xcfed5220);
            f.Arc(0,0,52,24,p,.52,0xcfffad32);
            f.Arc(0,0,51,23,p,.21,0xcfffee73);
        }
        for(int j=0;j<22;j++)
        {
            double u = Frac(t*2+j*.618), a = j*2.42+u*.36;
            double x = (48-2*u)*Cos(a), y = 22*Sin(a)+u*(16+j%4*3);
            double alpha = Sin(PI*u);
            f.Line(x,y,x+.7,y+3*alpha,Fade(j%2==0?Sun:Amber,alpha));
            f.Dot(x,y,Fade(Cream,alpha));
        }
    }

    static void FireBurst(Frame f,double t)
    {
        double radius = 14+40*Ease(Min(1,t*1.37)), alpha = Min(1,(1-t)*1.8);
        f.Oval(0,0,radius,radius*.49,Fade(0x63ff8c1a,alpha));
        f.Arc(0,0,radius,radius*.49,0,Turn,Fade(Coral,alpha));
        f.Arc(0,0,radius-1,radius*.49-1,0,Turn,Fade(Sun,alpha));
        f.Arc(0,0,radius-2,radius*.49-2,0,Turn,Fade(White,alpha));
        for(int j=0;j<9;j++)
        {
            double angle = Turn*j/9-t*.62;
            f.Arc(0,0,radius-5,radius*.49-3,angle,.45,Fade(Cream,alpha));
        }
    }

    static void PlumeBurst(Frame f,double t)
    {
        double radius = 14+40*Ease(Min(1,t*1.37)), alpha = Min(1,(1-t)*1.8);
        Glow(f,0,6,28,18,Sun,.67*Max(0,1-t*2));
        for(int j=0;j<16;j++)
        {
            double p = Turn*j/16-.65*t+.08*Sin(2.4*j);
            V a = (radius*Cos(p),radius*.49*Sin(p));
            double h = (6+j*5%14)*(1-t)*(.56+.48*Sin(PI*t*1.4));
            V b = a.Offset(7*Sin(p),h*.57), tip = a.Offset(-3*Sin(p*3),h);
            double w = (3.8+1.7*Cos(4.7*j))*(1-t);
            Brush(f,a,b,tip,w,Fade(Coral,alpha));
            Brush(f,a,b,tip.Offset(0,-.6),w*.68,Fade(Amber,alpha));
            Brush(f,a,b,tip.Offset(0,-2),w*.41,Fade(Cream,alpha));
            f.Line(tip.X,tip.Y+19*t,tip.X-1,tip.Y+19*t+2,Fade(Sun,alpha));
        }
    }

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
