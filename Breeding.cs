// PetitLabels · independent placement estimates. SPDX-License-Identifier: AGPL-3.0-only
#if PORTABLE
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

sealed class Family {
    public sealed class Pair {
        public readonly string Rank,Left,Right,Child;
        public Pair(string spec) {
            var t=spec.Split(' ');
            Rank=t[0];Left=t[1];Right=t[2];Child=t[3];
        }
    }
    public readonly string Name;
    public readonly Pair[] Pairs;
    Family(string name,string spec) {
        Name=name;
        Pairs=Array.ConvertAll(spec.Split(';'),s=>new Pair(s));
    }
    public string Flower(string shade) {
        return Name=="紫罗兰" && shade=="紫" ? Name : shade+Name;
    }

    // https://wiki.biligame.com/xbgd/杂交 — 13 families, 48 outcomes, 49 routes.
    // The rank is the child's quality, independent of its petal colour.
    public static readonly Family[] All={
        new Family("雏菊", "紫 淡粉 青夏 堇紫;蓝 青 青 青夏;蓝 白 黄 淡粉"),
        new Family("月季", "紫 紫霞 紫霞 黑绒;蓝 蓝 粉 紫霞;蓝 青 青 奶黄"),
        new Family("百合", "紫 紫霞 紫霞 黑绒;蓝 黄 白 灿黄;蓝 青 青 紫霞"),
        new Family("帝王花", "紫 瑰茶 瑰茶 炽霞;蓝 白 紫 奶桃;蓝 红 红 瑰茶"),
        new Family("朱顶红", "紫 雀黄 雀黄 青夏;蓝 橘 橘 雀黄;蓝 白 红 奶桃"),
        new Family("向日葵", "紫 炽橙 奶黄 淡粉;蓝 黄 红 炽橙;蓝 绿 绿 奶黄"),
        new Family("风铃草", "金 绯粉 绯粉 星漫;金 绯粉 淡蓝 星漫;紫 黄 浅粉 绯粉;蓝 黄 青 淡蓝;蓝 白 白 浅粉"),
        new Family("小丽花", "紫 淡粉 淡粉 嫣紫;紫 奶黄 淡粉 奶桃;蓝 黄 橙 淡粉;蓝 黄 青 奶黄"),
        new Family("紫罗兰", "金 嫣夜 嫣夜 雾绒;金 嫣夜 鹅黄 星什;紫 紫 嫣红 嫣夜;蓝 紫 粉 嫣红;蓝 粉 青 鹅黄"),
        new Family("美人蕉", "金 奶桃 玉金 香槟;紫 炽金 炽金 玉金;蓝 红 橙 奶桃;蓝 黄 黄 炽金"),
        new Family("百子莲", "紫 蓝白 白 摇蓝;紫 奶桃 紫 黑绒;蓝 白 蓝 蓝白;蓝 白 紫 奶桃"),
        new Family("冰凌花", "金 白 浅蓝 寒霜;紫 白 奶黄 浅蓝;蓝 白 橙 奶黄;蓝 白 红 奶桃"),
        new Family("大花马齿苋", "金 奶桃 奶桃 霞粉;金 黄 奶桃 绮霞;紫 白 嫣红 奶桃;蓝 白 紫 嫣红;蓝 黄 紫 炽橙"),
    };
}

// Published snapshots never change under the UI thread. Missing is distinct
// from zero: an unseen seed, bud or plant cannot be assumed to be absent.
sealed class FlowerStock {
    public readonly Dictionary<string,Color> Palette;
    readonly Dictionary<string,int> counts=new Dictionary<string,int>();
    readonly List<string> pending=new List<string>();
    public readonly int Seeds,Buds,Plants;
    public FlowerStock(string palette) {
        Palette=new Dictionary<string,Color>();
        foreach(string item in palette.Split(',')) {
            var v=item.Split(':');
            Palette.Add(v[0],Color.FromArgb(unchecked((int)0xFF000000) | Convert.ToInt32(v[1],16)));
        }
    }
    public FlowerStock(FlowerStock previous,string data) {
        Palette=previous.Palette;
        if(data=="") return;
        foreach(string item in data.Split(',')) {
            var v=item.Split(':');
            int q=int.Parse(v[1]);
            // A provisional loss is neither a confirmed zero nor usable stock.
            if(q==-1) {pending.Add(v[0]);continue;}
            counts.Add(v[0],q);
            if(q==0) continue;
            if(v[0].EndsWith("种子")) Seeds++;
            else if(v[0].EndsWith("苞")) Buds++;
            else Plants++;
        }
    }
    public string Pending(Family family) {
        var names=pending.FindAll(n=>n.Contains(family.Name));
        if(names.Count==0) return null;
        string label=names.Count==1?names[0]:names[0]+"等 "+names.Count+" 项";
        return label+"待确认，暂不计入。重新识别后自动更新";
    }
    public int? Total(string flower,bool includeSeeds) {
        int plants,buds,seeds=0;
        bool seen=counts.TryGetValue(flower+"株",out plants);
        seen|=counts.TryGetValue(flower+(flower.EndsWith("冰凌花")?"苞":"花苞"),out buds);
        if(includeSeeds) seen|=counts.TryGetValue(flower+"种子",out seeds);
        return seen ? (int?)(plants+buds+seeds) : null;
    }
    public int? Pairs(Family family,Family.Pair pair,bool includeSeeds) {
        int? a=Total(family.Flower(pair.Left),includeSeeds);
        if(pair.Left==pair.Right) return a/2;
        int? b=Total(family.Flower(pair.Right),includeSeeds);
        return a.HasValue && b.HasValue ? (int?)Math.Min(a.Value,b.Value) : null;
    }
}

sealed class BreedingPanel : NativeWindow, IDisposable {
    const int Width=504, Header=96, Row=22, Close=100;
    static readonly Color Paper=Color.FromArgb(255,251,233),Muted=Color.FromArgb(183,212,199),
        Gold=Color.FromArgb(255,216,103),Dark=Color.FromArgb(25,58,54);
    int selected;
    FlowerStock painted;
    Rectangle last;
    float scale;
    DateTime nextCheck;
    public bool Open;
    public bool Registered,Conflict;
    readonly IntPtr owner;

    public BreedingPanel(IntPtr owner) {this.owner=owner;}
    public void Shortcut(bool enable) {
        if(!enable) {
            if(Registered) Native.UnregisterHotKey(owner,4);
            Registered=Conflict=false;
        } else if(!Registered && !Conflict) {
            Registered=Native.RegisterHotKey(owner,4,0x4002,(int)Keys.D);
            Conflict=!Registered;
        }
    }
    public static Rectangle Bounds(Rectangle game,char mode,Family family) {
        // Stay above the expanded inventory; keep the compact view's top tools free.
        float s=Math.Min(game.Height/720f,game.Width/(2f*(Width+12)));
        int y=mode=='E'?5:116;
        return new Rectangle(game.Left+(int)(10*s),game.Top+(int)(y*s),
            (int)Math.Ceiling(Width*s),(int)Math.Ceiling((Header+family.Pairs.Length*Row+23)*s));
    }
    static RectangleF Button(int i) {
        return new RectangleF(10+69.5f*(i%7),29+24*(i/7),i==12?136:66,21);
    }
    public static int Hit(float x,float y) {
        if(x>=402 && x<=Width-6 && y>=2 && y<=27) return Close;
        for(int i=0;i<Family.All.Length;i++) if(Button(i).Contains(x,y)) return i;
        return -1;
    }
    int UnderPointer() {
        Point p=Cursor.Position;
        return Hit((p.X-last.Left)/scale,(p.Y-last.Top)/scale);
    }
    protected override void WndProc(ref Message m) {
        if(m.Msg==0x84) { // HTTRANSPARENT outside the flower buttons
            m.Result=new IntPtr(UnderPointer()<0?-1:1);return;
        }
        if(m.Msg==0x21) {m.Result=new IntPtr(3);return;} // MA_NOACTIVATE
        if(m.Msg==0x202 && Open && !Native.Game().IsEmpty) {
            int index=UnderPointer();
            if(index==Close) {Open=false;Hide();}
            else if(index>=0 && selected!=index) {selected=index;painted=null;}
            return;
        }
        base.WndProc(ref m);
    }

    static void Chip(Graphics g,RectangleF rect,float radius,Color color) {
        using(var p=Paint.Round(rect.X,rect.Y,rect.Width,rect.Height,radius))
        using(var b=new SolidBrush(color)) g.FillPath(b,p);
    }
    static void Text(Graphics g,Font f,Color color,float x,float y,string value) {
        using(var ink=new SolidBrush(color))
        using(var format=new StringFormat(StringFormat.GenericTypographic)) {
            format.Alignment=format.LineAlignment=StringAlignment.Center;
            format.FormatFlags|=StringFormatFlags.NoWrap;
            g.DrawString(value,f,ink,new PointF(x,y),format);
        }
    }
    static void Swatch(Graphics g,Font f,FlowerStock stock,float x,float y,string shade) {
        var c=stock.Palette[shade];
        Chip(g,new RectangleF(x-26,y-9,52,18),6,c);
        var ink=(c.R*299+c.G*587+c.B*114)>143000 ? Color.FromArgb(33,30,33) : Color.White;
        Text(g,f,ink,x,y,shade);
    }
    static void Count(Graphics g,Font f,float x,float y,int? amount,Color ink) {
        Text(g,f,amount.GetValueOrDefault()>0?ink:Muted,x,y,amount.HasValue?amount+" 对":"—");
    }
    public static void Render(Surface surface,Size size,FlowerStock stock,int selected) {
        surface.Ensure(size);
        var family=Family.All[selected];
        float s=size.Width/(float)Width;
        using(var g=Graphics.FromImage(surface.Image))
        using(var small=new Font("Microsoft YaHei UI",11,FontStyle.Regular,GraphicsUnit.Pixel))
        using(var body=new Font("Microsoft YaHei UI",12,FontStyle.Bold,GraphicsUnit.Pixel))
        using(var title=new Font("Microsoft YaHei UI",14,FontStyle.Bold,GraphicsUnit.Pixel)) {
            g.Clear(Color.Transparent);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(s,s);
            float height=size.Height/s;
            Chip(g,new RectangleF(0,0,Width,height),14,Color.FromArgb(140,187,160));
            Chip(g,new RectangleF(1,1,Width-2,height-2),13,Dark);
            Text(g,title,Gold,44,15,"花卉杂交");
            Text(g,small,Muted,243,15,String.Format("已识别   种子 {0} 种    花苞 {1} 种    花株 {2} 种",stock.Seeds,stock.Buds,stock.Plants));
            Text(g,small,Paper,451,15,"Ctrl + D   收起");
            for(int i=0;i<Family.All.Length;i++) {
                var r=Button(i);
                Chip(g,r,6,i==selected?Gold:Color.FromArgb(47,84,77));
                Text(g,body,i==selected?Dark:Paper,r.X+r.Width/2,r.Y+r.Height/2,Family.All[i].Name);
            }
            Text(g,small,Muted,32,86,"品质");
            Text(g,small,Muted,134,86,"亲本花色");
            Text(g,small,Muted,264,86,"目标花色");
            Text(g,small,Muted,361,86,"现可摆");
            Text(g,small,Muted,451,86,"含种子");
            for(int i=0;i<family.Pairs.Length;i++) {
                var pair=family.Pairs[i];
                float y=Header+(i+.5f)*Row;
                Color rank=pair.Rank=="金"?Gold:pair.Rank=="紫"?Color.FromArgb(215,178,255):Color.FromArgb(133,204,255);
                if(i%2==0) Chip(g,new RectangleF(8,y-11,Width-16,22),6,Color.FromArgb(34,70,65));
                Text(g,body,rank,32,y,pair.Rank);
                Swatch(g,body,stock,91,y,pair.Left);
                Text(g,body,Muted,134,y,"×");
                Swatch(g,body,stock,177,y,pair.Right);
                Text(g,title,Muted,220,y,"→");
                Swatch(g,body,stock,264,y,pair.Child);
                Count(g,body,361,y,stock.Pairs(family,pair,false),Paper);
                Count(g,body,451,y,stock.Pairs(family,pair,true),Gold);
            }
            string tip=stock.Seeds==0?"种子请在普通背包「种植及材料」中查看":
                       stock.Plants+stock.Buds==0?"请在岛建「植物」中翻看花苞和花株":
                       "各行独立计算，含种子为播种后可配对数";
            string pending=stock.Pending(family);
            Text(g,small,pending==null?Muted:Gold,Width/2,height-12,pending??(tip+"    ·    — 缺少记录"));
        }
    }
    public void Update(Rectangle game,char mode,FlowerStock stock,IntPtr target) {
        if(!Open || stock==null) {Hide();return;}
        var box=Bounds(game,mode,Family.All[selected]);
        bool changed=painted!=stock || last!=box;
        if(!changed && DateTime.UtcNow<nextCheck) return;
        if(Handle==IntPtr.Zero) {
            var p=Overlay.LayerParams("PetitLabels · 花卉杂交");
            p.ExStyle&=~0x20; // only this window needs clickable regions
            CreateHandle(p);
        }
        if(changed) {
            using(var surface=new Surface()) {
                Render(surface,box.Size,stock,selected);
                var origin=Point.Empty;
                var pos=box.Location;
                var size=box.Size;
                var blend=new Native.Blend{alpha=255,format=1};
                if(!Native.UpdateLayeredWindow(Handle,IntPtr.Zero,ref pos,ref size,surface.DC,ref origin,0,ref blend,2)) {
                    Hide();return;
                }
            }
            scale=box.Width/(float)Width;
            last=box;
            painted=stock;
        }
        if(changed || !DisplayLayer.InFront(Handle,target)) DisplayLayer.Present(Handle,box.Location,target);
        nextCheck=DateTime.UtcNow.AddMilliseconds(250);
    }
    public void Hide() {
        if(Handle!=IntPtr.Zero && !last.IsEmpty) DisplayLayer.Hide(Handle);
        painted=null;
        last=Rectangle.Empty;
    }
    public void Dispose() {
        Shortcut(false);
        if(Handle!=IntPtr.Zero) DestroyHandle();
    }
}
#endif
