// Offline GDI replay. No desktop access, local inventory or screenshot exports.
// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Collections.Generic;

class LayoutTests {
    static int cases,failed,matched,total;
    static void Check(bool ok,string message) {
        if(!ok) {failed++;Console.WriteLine(message);}
    }
    static void Draw(Graphics g,Bitmap src,Rectangle dest) {
        g.DrawImage(src,dest,new Rectangle(0,0,src.Width,src.Height),GraphicsUnit.Pixel);
    }
    // Build a right-anchored UI using the original height. Move the grid
    // independently of the toolbar so a fixed 14-column fit cannot pass.
    static int NativeLayout(Graphics g,Bitmap src,Rectangle r,char mode) {
        double s=r.Height/720.0;
        int width=(int)Math.Round(1280*s),right=r.Width-width;
        if(mode=='B'||mode=='N'||mode=='G') {
            int offset=mode=='G'?right/2:right;
            Draw(g,src,new Rectangle(offset,0,width,r.Height));
            return (int)Math.Round(offset/s);
        }
        int top=(int)Math.Round((mode=='E'?309:570)*s);
        int strip=(int)Math.Round(266*s);
        g.SetClip(new Rectangle(r.Width-strip,0,strip,top));
        Draw(g,src,new Rectangle(right,0,width,r.Height));
        g.SetClip(new Rectangle(0,top,r.Width,r.Height-top));
        Draw(g,src,new Rectangle((int)Math.Round(17*s),0,width,r.Height));
        g.ResetClip();
        return 17;
    }
    static int Matches(List<Item> source,List<Item> items,int dx,int width,bool build) {
        int good=0;
        foreach(Item expected in source) {
            int x=expected.X+dx;
            if(build && (x<65 || x>width-65)) continue;
            total++;
            if(items.Exists(t=>t.Name==expected.Name && t.Tint==expected.Tint &&
                Math.Abs(t.X-x)<=3 && Math.Abs(t.Y-expected.Y)<=3)) good++;
        }
        matched+=good;
        return good;
    }
    static void Replay(Reader reader,Bitmap src,string reference,Rectangle box,string kind) {
        char mode=reference[0];
        bool build=mode=='S'||mode=='E';
        string id=mode+" "+box.Size+" "+kind;
        int dx=0;
        using(var sample=new Bitmap(box.Width,box.Height,PixelFormat.Format32bppArgb)) {
            var dest=box;
            using(var g=Graphics.FromImage(sample)) {
                g.Clear(Color.Black);
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode=PixelOffsetMode.Half;
                if(kind=="native") dx=NativeLayout(g,src,box,mode);
                else {
                    if(kind!="stretch") {
                        dest.Width=Math.Min(box.Width,(int)Math.Round(box.Height*16.0/9));
                        dest.Height=Math.Min(box.Height,(int)Math.Round(box.Width*9.0/16));
                        dest.X=(box.Width-dest.Width)/2;
                        dest.Y=kind=="top"?0:(box.Height-dest.Height)/(kind=="bottom"?1:2);
                    }
                    Draw(g,src,dest);
                }
            }
            // Leave the prior page active when changing resolution.
            if(kind!="native") reader.Reset();
            var line=reader.Read(box,sample);
            var v=reader.View;
            cases++;
            if(line[0]!=mode || line.Length<2) {Check(false,id+" missing "+line[0]);return;}
            // Dialogue coordinates are centered. With side bars the
            // full-width and fitted viewports are physically equivalent.
            if(mode=='G' && kind=="center" && dest.Width<box.Width && v.Bounds==box) {
                dx=(v.Width-1280)/2;
                dest=box;
            }
            Check(v.Bounds==dest && v.Stretch==(kind=="stretch"),id+" wrong viewport "+v.Bounds);
            var items=Item.Parse(line);
            int before=total;
            // The supplied windowed frames may include a few extra pixels
            // horizontally. Account for the resize to a 1280-unit canvas.
            var original=Item.Parse(reference);
            int sourceWidth=(int)Math.Round(src.Width*720.0/src.Height);
            foreach(var tag in original) {
                if(mode=='N') tag.X+=1280-sourceWidth;
                else tag.X=(int)Math.Round(tag.X*1280.0/sourceWidth);
            }
            int hits=Matches(original,items,dx,v.Width,build);
            int count=total-before;
            Check(hits==count && items.Count==hits,id+" matches "+hits+"/"+count+" shown "+items.Count);
            var region=Paint.Region(v,mode);
            var origin=new Point(-327,183);
            var moved=new Rectangle(origin,v.Bounds.Size);
            var hover=new Viewport(moved,v.Stretch);
            foreach(Item tag in items) {
                double sx=kind=="stretch"?box.Width/1280.0:dest.Height/720.0;
                var cursor=new Point(origin.X+(int)Math.Round(tag.X*sx),
                                     origin.Y+(int)Math.Round(tag.Y*dest.Height/720.0));
                Check(hover.Hit(cursor,tag,2),id+" cursor mismatch");
                cursor.Offset((int)Math.Ceiling(50*sx),0);
                Check(!hover.Hit(cursor,tag,41),id+" adjacent cell");
            }
            Check(dest.Contains(region),id+" out of bounds");
            using(var surface=new Surface()) {
                Paint.Render(surface,v,region,line,-1,false);
                using(var g=Graphics.FromImage(sample)) g.DrawImageUnscaled(surface.Image,region.Location);
            }
            var again=reader.Read(box,sample);
            Check(again==line,id+" changed on recapture "+Item.Parse(again).Count+"/"+items.Count);
        }
    }
    public static int Main(string[] args) {
        if(args.Length<2) throw new ArgumentException("runtime and test images required");
        Program.Here=args[0];
        Environment.SetEnvironmentVariable("LABELS_FIXTURE",
            "{\"蓝色星球仪\":2,\"菠萝种子\":81,\"茄子种子\":33,\"番茄种子\":34,\"土豆种子\":24,\"玉米种子\":36,\"甜瓜种子\":29,\"卷心菜种子\":24}");
        foreach(var size in new[]{new Size(1280,720),new Size(1366,768),new Size(3840,2160)})
            Check(Viewport.Options(new Rectangle(-552,201,size.Width,size.Height)).Length==1,"16:9 must be single pass");
        var boxes=new[]{new Size(2560,1600),new Size(1920,1200),new Size(1440,1080),new Size(1280,1024),
                        new Size(2560,1080),new Size(3440,1440),new Size(3840,1080)};
        using(var scratch=new Surface())
        using(var reader=new Reader(Program.Here,true,scratch)) {
            for(int i=1;i<args.Length;i++) using(var src=new Bitmap(args[i])) {
                reader.Reset();
                var reference=reader.Read(new Rectangle(Point.Empty,src.Size),src);
                Console.WriteLine("Scene "+i+" "+reference[0]+" "+Item.Parse(reference).Count);
                if(reference.Length<2) {Check(false,"Missing reference");continue;}
                foreach(var size in boxes) {
                    var box=new Rectangle(Point.Empty,size);
                    foreach(var kind in new[]{"native","center","stretch","bottom","top"}) {
                        if((kind=="bottom" || kind=="top") && size.Width*9>size.Height*16) continue;
                        Replay(reader,src,reference,box,kind);
                    }
                }
            }
        }
        Console.WriteLine(cases+" layouts, "+matched+"/"+total+" matched, "+failed+" failures");
        return failed>0?1:0;
    }
}
