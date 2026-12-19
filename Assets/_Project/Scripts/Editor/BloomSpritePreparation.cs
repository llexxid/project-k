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
        Pyre = new Sheet("PhoenixPyre", 64, 72, 14, 16, 4, 16, true, Fire),
        Bird = new Sheet("PhoenixWings", 88, 96, 12, 16, 4, 16, true, Phoenix),
        Flare = new Sheet("PhoenixBurst", 96, 80, 28, 10, 5, 24, false, FireBurst),
        Plumes = new Sheet("PhoenixPlumes", 104, 96, 18, 10, 5, 24, false, PlumeBurst),
        Hole = new Sheet("AbyssVortex", 112, 96, 48, 18, 6, 15, true, Vortex),
        Shards = new Sheet("AbyssShards", 120, 104, 52, 18, 6, 15, true, Infall),
        Shock = new Sheet("AbyssBurst", 104, 96, 48, 10, 5, 24, false, VoidBurst),
        Cracks = new Sheet("AbyssFracture", 104, 104, 52, 10, 5, 24, false, Fracture),
        Circle = new Sheet("DawnCircle", 176, 112, 56, 14, 7, 20, true, Sunrise),
        Wings = new Sheet("DawnWings", 128, 80, 10, 14, 7, 20, true, Seraph),
        Rays = new Sheet("DawnRays", 144, 80, 12, 14, 7, 20, true, Benediction),
        Heal = new Sheet("DawnPulse", 56, 44, 14, 10, 5, 24, false, Pulse);

    internal static readonly Sheet[] Sheets =
        { Pyre, Bird, Flare, Plumes, Hole, Shards, Shock, Cracks, Circle, Wings, Rays, Heal };

#if UNITY_EDITOR
    public static void Prepare()
    {
        foreach (var sheet in Sheets)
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
                MageSkillAssetPreparation.WriteAtomically(RefinedMageSpritePreparation.Folder + sheet.Name + ".png",
                    texture.EncodeToPNG());
            }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
            RefinedMageSpritePreparation.PrepareSheet(sheet.Name, sheet.Width, sheet.Height, sheet.Count,
                sheet.Columns, (float)sheet.Anchor / sheet.Height);
        }
    }
#endif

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

        // Tapered quadratic stroke for individual flight feathers and solar flares.
        public void Feather(double x, double y, double cx, double cy, double tx, double ty, double width, uint color)
        {
            int n = Max(4,Pixel(Abs(cx-x) + Abs(cy-y) + Abs(tx-cx) + Abs(ty-cy)));
            for (int i = 0; i <= n; i++)
            {
                double t = (double)i/n, a = 1-t;
                double r = width * a * (.48 + 2.8*t);
                Oval(a*a*x+2*a*t*cx+t*t*tx, a*a*y+2*a*t*cy+t*t*ty, r,r,color);
            }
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

    const uint Red = 0xffae2c27, Coral = 0xffef4827, Amber = 0xffff8825, Sun = 0xffffcc41,
        Cream = 0xfffff2a0, White = 0xffffffe5;
    static void Fire(Frame f, double t)
    {
        // A narrow, rising helix opens into the bird's tail. Sparks climb independently.
        f.Oval(0,0,25,8,0x71b52d24);
        for (int j=0; j<3; j++)
        {
            double angle = Turn*(t*2+j/3d);
            f.Arc(0,0,26,8,angle,1.72,Coral);
            f.Arc(0,0,25,7,angle,.96,Sun);
            // Outline the complete ribbon before painting its hot inner edge.
            for (int pass=0; pass<3; pass++)
            for (int i=0; i<=80; i++)
            {
                double u = i/80d, a = angle - u*8;
                double x = (12 + 9*Cos(u*Turn)) * Cos(a);
                double y = u*36+4*Sin(a);
                double r = (3.1-1.9*u)*(1+.24*Sin(3*a));
                if (pass==0) f.Oval(x,y,r+1,r+.6,Sin(a)>0 ? Red : Coral);
                else if (pass==1) f.Oval(x,y,r,r*.70,Sin(a)>0 ? Coral : Amber);
                else if (Sin(a)<.42) f.Oval(x,y-.5,r*.34,.5,Sin(a)<-.68 ? Cream : Sun);
            }
        }
        for (int j=0; j<18; j++)
        {
            double u = Frac(t*(1+j%2)+j*.618), a = j*2.4+u*4;
            double x = (23+4*Sin(a))*Cos(a), y = 2+u*(33+j%5*4);
            f.Line(x,y,x+Sin(a),y+2+j%3,Fade(j%2==0?Sun:Amber,Sin(PI*u)));
        }
    }

    static void Phoenix(Frame f, double t)
    {
        double phase = Turn*t;
        double y = 37 + 3*Sin(phase), lift = Cos(phase-.6);
        for (int s = -1; s<=1; s+=2)
        {
            double elbow = y+9+3*lift;
            for (int j=4; j>=0; j--)
            {
                double x = s*(36-j*2-3*lift), tip = y+20-7.1*j+lift*(13-j*1.6)+2*Sin(phase-j*.65);
                double cx = s*(25-j*1.6), cy = elbow-6-j*3.2;
                f.Feather(s*3,y-3,cx,cy,x,tip,4,Red);
                f.Feather(s*3,y-3,cx,cy+1,x,tip,3.1,j%2==0?Coral:Amber);
                f.Feather(s*3,y-1,cx,cy+2,x-s,tip-1,1.55,j==0?Cream:Sun);
            }
            f.Feather(s*2,y-2,s*12,elbow+6,s*26,elbow+lift*6,3.6,Amber);
            f.Feather(s*2,y,s*13,elbow+6,s*26,elbow+lift*6,2,Sun);
            f.Feather(s*2,y,s*13,elbow+5,s*21,elbow+lift*4,1,Cream);
            for (int i=0;i<3;i++)
                f.Feather(s*3,y,s*(9+i*3),elbow-4-i*2,s*(12+i*3),y-5-i*1.5,2.2,i==1?Amber:Sun);
            double bend = 5*Sin(phase*2+s);
            f.Feather(0,y-3,s*12+bend,y-18,s*7-bend,7,4.5,Coral);
            f.Feather(0,y-3,s*12+bend,y-18,s*7-bend,7,2,Sun);
            f.Feather(0,y+1,s*6,y-11,s*2,y-17,5.1,Amber);
        }
        f.Feather(-3,y+5,5,y-4,0,y-21,5,Sun);
        f.Feather(-3,y+6,3,y-2,0,y-14,3.4,Cream);
        // Swept crown, hooked bill and a single contrasting eye in profile.
        f.Feather(-4,y+12,5,y+6,0,y-10,6,Red);
        f.Feather(-4,y+12,4,y+5,0,y-12,4.8,Sun);
        f.Feather(-4,y+12,6,y+9,12,y+20+3*lift,4,Coral);
        f.Feather(-4,y+13,6,y+16,5,y+25+lift,2.8,Sun);
        f.Oval(-5,y+11,6,5,Red);
        f.Oval(-5,y+12,5,4,Amber);
        f.Oval(-6,y+12,4,3,Cream);
        f.Feather(-9,y+11,-16,y+11,-14,y+5,2.8,Red);
        f.Feather(-9,y+11,-15,y+11,-14,y+7,1.8,Sun);
        f.Line(-9,y+13,-4,y+15,Coral);
        f.Line(-8,y+12,-6,y+13,0xff482333);
        f.Dot(-7,y+11,0xff482333);
        f.Feather(-4,y+10,3,y,0,y-8,2.5,White);
        for (int j=0; j<10; j++)
        {
            double u = Frac(t*2+j*.3819);
            double x = (j%2==0?1:-1)*(15+j*2+3*Sin(j+u*7));
            double h = 27+u*(33+j%3*7);
            f.Line(x,h,x-1,h+3,Fade(Amber,Sin(PI*u)));
            f.Dot(x,h,Fade(Cream,Sin(PI*u)));
        }
    }

    static void FireBurst(Frame f, double t)
    {
        double radius = 6+27*Ease(t), a = Min(1,(1-t)*2);
        f.Arc(0,0,radius,radius*.51,0,Turn,Fade(Sun,a));
        f.Arc(0,1,radius-1,radius*.51-1,0,Turn,Fade(White,a));
        for (int j=0; j<20;j++)
        {
            double p = Turn*j/20+.27*t;
            double x = (radius+j%5)*Cos(p), y = (radius*.53+j%4)*Sin(p)+t*11;
            f.Feather(x,y,x+3,y+6,x+2*Sin(31*j),y+(1-t)*(8+j%7),2.8*(1-t),Fade(j%2==0?Coral:Amber,a));
            f.Line(x,y,x+1,y+2,Fade(Cream,a));
        }
        if (t<.6)
        {
            f.Oval(0,6,18-25*t,11-17*t,Sun);
            f.Star(0,8,Pixel(14-18*t),White);
        }
    }

    static void PlumeBurst(Frame f, double t)
    {
        for (int s=-1;s<=1;s+=2)
        for (int i=0; i<7; i++)
        {
            double x = s*(15+4*i+7*t), y = 8+(1-i*.14)*(21+32*Ease(t))+t*8;
            double root = t*t, opacity = Min(1,2*(1-t)), r = (1-t)*5;
            double sx = x*root, sy = y*root+3;
            double cx = x*.86, cy = sy+(y-sy)*.2;
            f.Feather(sx,sy,cx,cy,x,y,r+1,Fade(Coral,opacity));
            f.Feather(sx,sy,cx,cy,x,y,r,Fade(Sun,opacity));
            f.Feather(sx,sy,cx,cy,x,y,r*.48,Fade(White,opacity));
            f.Line(x,y+2,x+s,y+5,Fade(Sun,opacity));
        }
    }
    const uint Ink = 0xff100f25, Deep = 0xff302052, Iris = 0xff6432a1,
        Violet = 0xffaf58e0, Lilac = 0xffe3a0ff, Astral = 0xffd0f8ff;

    static void Vortex(Frame f, double t)
    {
        double phase = Turn*t, heart = 12+1.5*Sin(2*phase);
        f.Oval(0,0,36,25,0x85352057);
        for (int j=0;j<3;j++)
        {
            for (int pass=0; pass<4; pass++)
            for (int i=0; i<=118; i++)
            {
                double u = i/118d, a = phase + j*Turn/3 + 4.7*u;
                double r = 42-33*u;
                double x = r*Cos(a), y = r*(.71*Sin(a)+.18*Cos(a));
                double w = .5+7*u;
                if (pass==0) f.Oval(x,y,w+1,.82*w+1,Ink);
                else if (pass==1) f.Oval(x,y,w,w*.74,Deep);
                else if (pass==2) f.Oval(x,y,w*.72,w*.54,Iris);
                else f.Oval(x,y,w*.27,w*.19,u>.65 ? Lilac : Violet);
            }
            f.Arc(0,0,41,29,phase+j*Turn/3-.72,.68,Lilac,7);
        }
        // The tilted accretion ring is occulted by the black core on the far side.
        f.Oval(0,0,heart+5,heart+4,Deep);
        f.Oval(0,0,heart+3,heart+2,Violet);
        f.Oval(0,0,heart+1,heart,Lilac);
        f.Oval(0,0,heart,heart-1,Ink);
        f.Oval(0,0,heart*.77,heart*.74,0xff08091a);
        for(int j=0;j<2;j++)
        {
            f.Arc(0,0,heart+2,heart+1,phase*2+PI*j,1.76,Astral);
            f.Arc(0,0,heart+6,heart+4,phase*2+PI*j+.4,.82,Violet);
        }
        f.Arc(0,0,31,8,PI,PI,Lilac,6);
        f.Arc(0,-1,31,8,PI,PI,Violet,6);
        f.Arc(0,0,31,8,PI+.32,2.36,Astral,6);
    }

    static void Infall(Frame f, double t)
    {
        for(int i=0;i<14;i++)
        {
            double u = Frac(t + i*.61803), r = 50-38*u;
            double angle = i*4.17+u*1.8+u*u*3.4;
            double x = r*Cos(angle), y = r*(.74*Sin(angle)+.18*Cos(angle));
            double a = Min(1,Min(u,1-u)*6), size = 1+i%3;
            f.Arc(0,0,r,r*.74,angle-.45,.42,Fade(i%2==0?Violet:Iris,a),r*.18);
            f.Feather(x-size,y+size,x-size,y-size,x+size*1.4,y-size*.6,size*.86,Fade(Deep,a));
            f.Line(x-size,y+size,x+size,y-size*.45,Fade(i%2==0?Lilac:Violet,a));
            f.Dot(x-size,y+size,Fade(Astral,a));
        }
    }

    static void VoidBurst(Frame f, double t)
    {
        double r = 12+29*Ease(t), alpha = Min(1, (1-t)*2);
        f.Oval(0,0,r,.81*r,Fade(0xb6241035,alpha));
        for (int i=0;i<10;i++)
        {
            double a = Turn*i/10+.6*t;
            f.Arc(0,0,r,.81*r,a,.49,Fade(Lilac,alpha),4);
            f.Arc(0,0,r-1,.81*r-1,a,.49,Fade(White,alpha),4);
            f.Arc(0,0,r-3,.81*r-3,a+.14,.35,Fade(Violet,alpha),4);
        }
        if (t < .7)
        {
            double k = 1-t/.7;
            f.Oval(0,0,17*k,17*k,Ink);
            f.Oval(0,0,13*k,13*k,Violet);
            f.Oval(0,0,10*k,10*k,Astral);
            f.Star(0,0,Pixel(26*k),White);
        }
    }

    static void Fracture(Frame f, double t)
    {
        for (int j=0;j<14;j++)
        {
            double a = Turn*j/14 + .24*Sin(j*3.5);
            double r = (17+j%4*6+11*Ease(t)), alpha = Min(1, (1-t)*2.4);
            double x = r*Cos(a), y = r*Sin(a), bend = 7*Cos(j*7)*(1-t);
            double sx = x*t*t, sy = y*t*t;
            double width = (1-t)*(j%2==0?3.3:1.8);
            f.Feather(sx,sy,x*.8-bend,y*.62+bend,x,y,width+1,Fade(Iris,alpha));
            f.Feather(sx,sy,x*.8-bend,y*.62+bend,x,y,width,Fade(Violet,alpha));
            double mx = x*.62-bend, my = y*.62+bend;
            f.Line(sx,sy,mx,my,Fade(Astral,alpha),width*.33);
            f.Line(mx,my,x,y,Fade(Astral,alpha));
            f.Line(x,y,x-3,y+5,Fade(Ink,alpha),1);
            f.Line(x-3,y+1,x-1,y+3,Fade(Lilac,alpha));
            f.Dot(x+3,y-2,Fade(White,alpha));
        }
        if (t<.5) f.Star(0,0,Pixel(25-40*t),White);
    }
    const uint Honey = 0xffc18138, Gold = 0xffffcc60, Fern = 0xff2b997e,
        Mint = 0xff69e9b0, Frost = 0xffc0ffe0;

    static void Sunrise(Frame f, double t)
    {
        // First heal lands after .32 s. Each subsequent pulse takes exactly .7 s.
        double pulse = Frac(t - .32/.7), r = 7+72*Ease(pulse);
        f.Oval(0,0,82,47,0x202bb581);
        f.Arc(0,0,82,47,0,Turn,Fern);
        f.Arc(0,0,81,46,0,Turn,Mint);
        f.Arc(0,0,73,41,0,Turn,0xc7f6cb66);
        f.Arc(0,0,r,r*.55,0,Turn,Fade(White,1-pulse*.88));
        f.Arc(0,0,r-2,r*.55-1,0,Turn,Fade(Mint,1-pulse));
        for (int j=0;j<16;j++)
        {
            double a = j*Turn/16, x = 77*Cos(a), y = 44*Sin(a);
            f.Arc(0,0,84,49,a+.085,.22,Gold);
            if (j%4==0)
            {
                f.Line(x-5,y,x,y+4,Gold); f.Line(x,y+4,x+5,y,Gold);
                f.Line(x-5,y,x,y-4,Gold); f.Line(x,y-4,x+5,y,Gold);
                f.Star(x,y,2,White);
            }
            else f.Star(x,y,1,Mint);
            double orbit = a + Turn*t/16;
            f.Dot(81*Cos(orbit),46*Sin(orbit),White);
        }
    }

    static void Seraph(Frame f, double t)
    {
        double beat = Cos(Turn*(t-.32/.7)), y = 24+1.2*beat;
        for (int j=0;j<11;j++)
        {
            double a=PI*j/10;
            f.Line(14*Cos(a),y+14*Sin(a), (j%2==0?23:19)*Cos(a),
                y+(j%2==0?23:19)*Sin(a),Gold);
        }
        f.Oval(0,y,15,15,Honey);
        f.Oval(0,y,14,14,Gold);
        f.Oval(0,y,12,12,Cream);
        f.Arc(0,y,11,11,0,Turn,White);
        for (int s=-1; s<=1; s+=2)
        {
            double lift = 4*beat;
            for (int j=5; j>=0; j--)
            {
                double x = s*(54-4*j+beat*2), h = y+16-7*j+lift;
                double cx=s*(34-3*j), cy=y-8-2*j+lift*.5;
                f.Feather(s*6,y-5,cx,cy,x,h,4.2,Fern);
                f.Feather(s*6,y-4,cx,cy,x,h,3.3,Mint);
                f.Feather(s*6,y-3,cx,cy+2,x,h,2.4,j%2==0?White:Frost);
            }
            f.Feather(s*6,y-4,s*28,y+4,s*52,y+18+lift,3.7,Honey);
            f.Feather(s*6,y-3,s*28,y+5,s*52,y+18+lift,3,Gold);
            f.Feather(s*6,y-1,s*28,y+6,s*52,y+18+lift,1.4,White);
            for(int j=0;j<3;j++)
                f.Feather(s*(10+j*5),y-4+j*2,s*(14+j*6),y-8+j*2,s*(17+j*7),y-5+j*3,1.8,Cream);
        }
        // A green jewel and sunlit cross stay fixed to the rising crest.
        f.Line(0,y-20,0,y+10,Fern,4);
        f.Line(-10,y-1,10,y-1,Fern,4);
        f.Line(0,y-20,0,y+10,White,2.7);
        f.Line(-10,y-1,10,y-1,White,2.7);
        f.Oval(0,y-1,5,5,Gold);
        f.Oval(0,y-1,3.5,3.5,Fern);
        f.Star(0,y-1,2,Mint);
        f.Dot(-1,y,White);
        f.Star(0,y+15,2,White);
    }

    static void Benediction(Frame f, double t)
    {
        for(int j=0;j<12;j++)
        {
            double u = Frac(t+j*.618), a = Sin(PI*u);
            double x = (j%2==0?-1:1)*(14+j*4)+1.6*Sin(Turn*u);
            double y = 1+(35+j%4*7)*u;
            f.Line(x,y-6,x,y,Fade(0x89ffee97,a));
            f.Star(x,y,j%3==0?2:1,Fade(j%2==0?Frost:Cream,a));
        }
    }

    static void Pulse(Frame f, double t)
    {
        double r = 7+17*Ease(t), a = Min(1,(1-t)*1.6);
        f.Arc(0,0,r,r*.42,0,Turn,Fade(Mint,a));
        f.Arc(0,1,r-1,r*.42,0,Turn,Fade(Cream,a));
        for(int s=-1;s<=1;s+=2)
        {
            double x = s*(10+10*t), y = 3+16*Ease(t);
            f.Star(x,y,2,Fade(White,a));
            f.Feather(s*5,0,s*16,1,s*21,6+5*t,2*(1-t),Fade(Gold,a));
        }
    }
}
