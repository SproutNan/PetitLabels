// Build with Labels.cs and Breeding.cs, /define:PORTABLE /main:BreedingTests.
// Offline only. Optional samples: ordinary seed bag, compact flowers, expanded plants.
// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.IO;
using System.Threading;

static class BreedingTests {
    static void Check(bool ok,string what) {
        if(!ok) {Console.WriteLine("Failed "+what);throw new Exception(what);}
    }
    static Family FamilyByName(string name) {
        return Array.Find(Family.All,f=>f.Name==name);
    }
    static void Rules(FlowerStock palette) {
        int routes=0;
        var children=new HashSet<string>();
        foreach(var family in Family.All) {
            int last=-1;
            foreach(var pair in family.Pairs) {
                int rank="金紫蓝".IndexOf(pair.Rank);
                Check(rank>=0 && rank>=last,"rank");
                last=rank;
                foreach(string c in new[]{pair.Left,pair.Right,pair.Child})
                    Check(palette.Palette.ContainsKey(c),"missing "+c);
                string a=family.Flower(pair.Left),b=family.Flower(pair.Right);
                string suffix=a.EndsWith("冰凌花")?"苞":"花苞";
                string input=a+"株:3,"+a+suffix+":4,"+a+"种子:6,"+a+":30";
                if(a!=b) input+=","+b+"株:8";
                var stock=new FlowerStock(palette,input);
                Check(stock.Pairs(family,pair,false)==(a==b?3:7),"ready "+a);
                Check(stock.Pairs(family,pair,true)==(a==b?6:8),"seed "+a);
                Check(!palette.Pairs(family,pair,true).HasValue,"missing");
                children.Add(family.Flower(pair.Child));
                routes++;
            }
        }
        Check(Family.All.Length==13 && routes==49 && children.Count==48,"route table");
        var bell=FamilyByName("风铃草");
        var sample=new FlowerStock(palette,"绯粉风铃草株:9,淡蓝风铃草花苞:8");
        Check(sample.Pairs(bell,bell.Pairs[0],true)==4 && sample.Pairs(bell,bell.Pairs[1],true)==8,"shared stock");
        var lastPair=new FlowerStock(palette,"绯粉风铃草株:1,淡蓝风铃草花苞:1");
        Check(lastPair.Pairs(bell,bell.Pairs[1],false)==1,"last cross");
        var maybe=new FlowerStock(lastPair,"绯粉风铃草株:-1,淡蓝风铃草花苞:1,绯粉风铃草种子:2");
        Check(maybe.Plants==0 && maybe.Buds==1 && maybe.Seeds==1,"pending stack types");
        Check(!maybe.Pairs(bell,bell.Pairs[1],false).HasValue && maybe.Pairs(bell,bell.Pairs[1],true)==1,"pending vs seeds");
        Check(maybe.Pending(bell).Contains("绯粉风铃草株") && maybe.Pending(FamilyByName("百合"))==null,"family hint");
        var empty=new FlowerStock(maybe,"绯粉风铃草株:0,淡蓝风铃草花苞:1");
        Check(empty.Pairs(bell,bell.Pairs[1],false)==0 && empty.Pending(bell)==null,"exhaustion");
        var partial=new FlowerStock(empty,"绯粉风铃草株:1,绯粉风铃草花苞:-1,淡蓝风铃草花苞:1");
        Check(partial.Pairs(bell,bell.Pairs[0],false)==0 && partial.Pairs(bell,bell.Pairs[1],false)==1,"other stage retained");
        var violet=FamilyByName("紫罗兰");
        Check(violet.Flower("紫")=="紫罗兰" && violet.Flower("青")=="青紫罗兰","violet");
        Check(new FlowerStock(palette,"青月季株:1").Pairs(FamilyByName("月季"),FamilyByName("月季").Pairs[2],false)==0,"single");
        Check(BreedingPanel.Hit(20,35)==0 && BreedingPanel.Hit(468,62)==12 &&
              BreedingPanel.Hit(32,148)==-1,"hit areas");
        foreach(var size in new[]{new Size(800,600),new Size(1280,720),new Size(2560,1600),new Size(3840,2160),new Size(3440,1440)}) {
            var game=new Rectangle(new Point(-210,182),size);
            for(int i=0;i<Family.All.Length;i++) {
                var box=BreedingPanel.Bounds(game,'E',Family.All[i]);
                Check(game.Contains(box) && box.Right<=game.Left+game.Width/2 && box.Bottom<=game.Top+game.Height/3,"geometry");
                using(var layer=new Surface()) BreedingPanel.Render(layer,box.Size,sample,i);
            }
        }
        Console.WriteLine("49 routes, colours, order, inputs, reuse, hit areas and 65 layouts OK");
    }
    static void Read(Reader reader,string path,char mode) {
        using(var image=new Bitmap(path)) Read(reader,image,mode);
    }
    static void Read(Reader reader,Bitmap image,char mode) {
        reader.Reset();
        var box=new Rectangle(Point.Empty,image.Size);
        for(int i=0;i<4;i++) {
            if(i>0) Thread.Sleep(150);
            string line=reader.Read(box,image);
            Check(line[0]==mode && line.Length>1 && line.IndexOf('\t')<0,"response");
        }
    }
    // Simulate consuming a stack in the 4K plant fixture. Exercise actual
    // capture, cell tracking, quantity reading, snapshot protocol and totals.
    static void Depletion(Reader reader,string path) {
        using(var full=new Bitmap(path))
        using(var moved=new Bitmap(full))
        using(var tail=new Bitmap(full)) {
            Check(reader.Flowers.Total("橙美人蕉",false)==1 && reader.Flowers.Total("紫百子莲",false)==5,"before");
            var last=new Rectangle(1158*3,623*3,87*3,77*3);
            using(var g=Graphics.FromImage(moved)) {
                var strip=new Rectangle(897*3,623*3,261*3,77*3);
                g.DrawImage(full,strip,984*3,623*3,strip.Width,strip.Height,GraphicsUnit.Pixel);
                g.FillRectangle(Brushes.Black,last);
            }
            Read(reader,moved,'E');
            Check(reader.Flowers.Total("橙美人蕉",false)==0 && reader.Flowers.Total("紫百子莲",false)==5,"filled gap");
            Read(reader,full,'E');
            using(var g=Graphics.FromImage(tail)) g.FillRectangle(Brushes.Black,last);
            Read(reader,tail,'E');
            var family=FamilyByName("百子莲");
            Check(reader.Flowers.Total("紫百子莲",false)==4 && reader.Flowers.Pending(family)!=null,"uncertain tail");
            Read(reader,full,'E');
            Check(reader.Flowers.Total("紫百子莲",false)==5 && reader.Flowers.Pending(family)==null,"recovered");
        }
        Console.WriteLine("Depletion, pending and recovery replay passed");
    }
    static void Sample(FlowerStock stock,string family,string output) {
        int index=Array.FindIndex(Family.All,f=>f.Name==family);
        using(var surface=new Surface()) {
            var area=BreedingPanel.Bounds(new Rectangle(0,0,2560,1440),'E',Family.All[index]);
            BreedingPanel.Render(surface,area.Size,stock,index);
            surface.Image.Save(output,ImageFormat.Png);
        }
    }
    static void Sunflowers(FlowerStock stock,int red,int yellow,int green) {
        var family=FamilyByName("向日葵");
        Console.WriteLine("Seed types "+stock.Seeds+", plants "+stock.Plants+", buds "+stock.Buds);
        foreach(var item in new[]{"红向日葵","黄向日葵","绿向日葵"})
            Console.WriteLine(item+" "+stock.Total(item,false)+" / "+stock.Total(item,true));
        Check(stock.Total("红向日葵",false)==red && stock.Total("黄向日葵",false)==yellow &&
              stock.Total("绿向日葵",false)==green,"stage counts");
        Check(stock.Pairs(family,family.Pairs[1],false)==Math.Min(red,yellow),"cross");
        Check(stock.Pairs(family,family.Pairs[1],true)==Math.Min(red+20,yellow+16),"seed cross");
        Check(stock.Pairs(family,family.Pairs[2],true)==(green+16)/2,"self");
    }
    [STAThread] static void Main(string[] args) {
        Program.Here=args[0];
        Environment.SetEnvironmentVariable("LABELS_FIXTURE","{\"红向日葵株\":555}");
        using(var surface=new Surface())
        using(var reader=new Reader(Program.Here,true,surface)) {
            Check(reader.Flowers==null,"must start disabled");
            reader.SetFlowerScan(true);
            var blank=reader.Flowers;
            Check(!blank.Total("红向日葵",true).HasValue,"no stale counts");
            Rules(blank);
            if(args.Length>1) {
                Read(reader,args[1],'B');
                Check(reader.Flowers.Seeds==15 && reader.Flowers.Plants==0 && reader.Flowers.Buds==0,"bag");
                Read(reader,args[2],'S');
                Sunflowers(reader.Flowers,12,22,4);
                Read(reader,args[3],'E');
                if(args.Length==5) {
                    Sample(reader.Flowers,"向日葵",Path.Combine(args[4],"sunflower.png"));
                    Sample(new FlowerStock(blank,"绯粉风铃草株:-1,淡蓝风铃草花苞:1,绯粉风铃草种子:2,浅粉风铃草株:4,黄风铃草株:0"),
                           "风铃草",Path.Combine(args[4],"pending.png"));
                    Sample(new FlowerStock(blank,"绯粉风铃草株:9,淡蓝风铃草花苞:8,黄风铃草株:4,浅粉风铃草株:14,青风铃草种子:5,白风铃草种子:13,黄风铃草种子:3"),
                           "风铃草",Path.Combine(args[4],"bell.png"));
                }
                Sunflowers(reader.Flowers,26,33,35);
                Depletion(reader,args[3]);
                reader.ClearCollection();
                Read(reader,args[2],'S');
                Check(reader.Flowers.Seeds==0 && reader.Flowers.Total("红向日葵",true)==12,"clear");
            }
            reader.SetFlowerScan(false);
            Check(reader.Flowers==null,"disable");
            reader.SetFlowerScan(true);
            Check(reader.Flowers.Seeds+reader.Flowers.Plants+reader.Flowers.Buds==0,"new session");
        }
        Console.WriteLine("Breeding tests passed");
    }
}
