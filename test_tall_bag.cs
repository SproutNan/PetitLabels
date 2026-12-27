// A real, extended 16:10 bag has a ninth row. Resizing a normal
// 16:9 reference to a taller box cannot exercise this layout.
// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.Threading;

class TallBagTests {
    static readonly string[] Names=("小麦 番茄 甜瓜 水稻 土豆 菠萝 卷心菜 辣椒 玉米 草莓 黄瓜 胡萝卜 茄子 大蒜 火龙果 蓝莓 "+
        "白百合 黄百合 紫罗兰 青百合 青雏菊 青月季 红向日葵 黄向日葵 绿向日葵 红帝王花 橘朱顶红 红朱顶红 "+
        "白朱顶红 青紫罗兰 白冰凌花 杉树 李树 芒果树 禾夏花树").Split(' ');
    static readonly int[] Counts={22,34,29,29,24,81,24,12,36,20,24,32,33,44,67,97,
        20,15,5,14,6,14,20,16,16,18,14,17,17,2,7,26,5,16,24};
    static int errors;
    static void Check(bool ok,string message) {
        if(!ok) {Console.WriteLine(message);errors++;}
    }
    static void Replay(Reader reader,Bitmap source,Size size,bool extend=false) {
        var area=new Rectangle(Point.Empty,size);
        using(var sample=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppArgb)) {
            using(var g=Graphics.FromImage(sample)) {
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode=PixelOffsetMode.Half;
                if(!extend) g.DrawImage(source,area,new Rectangle(Point.Empty,source.Size),GraphicsUnit.Pixel);
                else {
                    // Preserve icon shape when switching from the windowed
                    // client to fullscreen: pin the list to the top, the
                    // shortcuts to the middle and search to the bottom.
                    int h=(int)Math.Round(source.Height*size.Width/(double)source.Width);
                    int extra=size.Height-h;
                    int bar=size.Width-(int)(size.Width*.073);
                    int foot=(int)(size.Height*.91);
                    var rect=new Rectangle(Point.Empty,source.Size);
                    g.SetClip(new Rectangle(0,0,bar,foot));
                    g.DrawImage(source,new Rectangle(0,0,size.Width,h),rect,GraphicsUnit.Pixel);
                    g.SetClip(new Rectangle(bar,0,size.Width-bar,foot));
                    g.DrawImage(source,new Rectangle(0,extra/2,size.Width,h),rect,GraphicsUnit.Pixel);
                    g.SetClip(new Rectangle(0,foot,size.Width,size.Height-foot));
                    g.DrawImage(source,new Rectangle(0,extra,size.Width,h),rect,GraphicsUnit.Pixel);
                    g.ResetClip();
                }
            }
            reader.ClearCollection();
            string result=reader.Read(area,sample);
            var v=reader.View;
            var items=Item.Parse(result);
            Console.WriteLine(size+" "+result[0]+" tall="+v.TallBag+" labels="+items.Count);
            Check(v.TallBag && result[0]=='B', "wrong viewport");
            Check(items.Count==36 && items.Exists(tag=>tag.Name=="丰硕茄子株"),"crop");
            if(items.Count==0) return;
            var region=Paint.Region(v,'B');
            Check(area.Contains(region),"bounds");
            for(int i=0;i<Names.Length;i++) {
                var name=Names[i]+"种子";
                Item t=items.Find(tag=>tag.Name==name);
                Check(t!=null,"miss "+name);
                if(t==null) continue;
                int x=(int)((921+(i%4)*70)*size.Width/1280.0);
                int y=(int)((96+(i/4)*69)*size.Width/1280.0);
                Check(v.Hit(new Point(x,y),t,31),"hover "+name);
                Check(region.Contains((int)(t.X*v.ScaleX),(int)((t.Y-34)*v.ScaleY)),"clip "+name);
            }
            using(var surface=new Surface()) {
                Paint.Render(surface,v,region,result,-1,false);
                using(var g=Graphics.FromImage(sample)) g.DrawImageUnscaled(surface.Image,region.Location);
            }
            for(int k=0;k<3;k++) {
                if(k>0) Thread.Sleep(150);
                var next=reader.Read(area,sample);
                Check(result==next,"recapture "+k+" items="+Item.Parse(next).Count);
            }
            string stock=reader.PreviewCounts().Replace(" ","");
            for(int i=0;i<Names.Length;i++)
                Check(stock.Contains("\""+Names[i]+"种子\":"+Counts[i]+",") ||
                      stock.Contains("\""+Names[i]+"种子\":"+Counts[i]+"}"),"count "+Names[i]);
            Check(stock.Contains("\"丰硕茄子株\":2") && stock.Split(':').Length==37,"stock");
        }
    }
    public static int Main(string[] args) {
        Program.Here=args[0];
        using(var source=new Bitmap(args[1]))
        using(var surface=new Surface())
        using(var reader=new Reader(Program.Here,true,surface)) {
            Replay(reader,source,new Size(2560,1600),true);
            foreach(var size in new[]{source.Size,new Size(2560,1600),new Size(1920,1200),
                                    new Size(1680,1050),new Size(1280,800)})
                Replay(reader,source,size);
        }
        Console.WriteLine("errors="+errors);
        return errors==0?0:1;
    }
}
