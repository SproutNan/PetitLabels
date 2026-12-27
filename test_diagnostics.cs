// Compile together with Labels.cs using /define:PORTABLE /main:DiagnosticsTests.
// No running game, live inventory, clipboard or tray required.
using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;

static class DiagnosticsTests {
    static void Expect(Diagnostics d,string text) {
        d.Evaluate();
        if(!d.Headline.Contains(text) || String.IsNullOrEmpty(d.Advice) ||
           !d.CopyText().Contains(d.Headline)) throw new Exception(text+" / "+d.CopyText());
    }
    static Health State(string flags) {
        return new Health(new[]{flags,"53","16"},0);
    }
    [STAThread] public static void Main(string[] args) {
        Application.EnableVisualStyles();
#if PORTABLE
        // Render off-screen only. Reading right to left, the white ending
        // follows the highlighted mode, with room before the card border.
        foreach(float scale in new[]{1f,1.25f,1.5f,1.75f,2f,2.5f,3f})
        using(var card=new Surface()) {
            StartupNotice.Render(card,SystemIcons.Application,scale);
            var image=card.Image;
            int gold=0,white=0;
            for(int x=(int)(62*scale);x<image.Width-3*scale;x++)
                for(int y=(int)(10*scale);y<image.Height-10*scale;y++) {
                    var pixel=image.GetPixel(x,y);
                    if(pixel.R>220 && pixel.G>180 && pixel.B<140) gold=x;
                    if(pixel.R>220 && pixel.G>220 && pixel.B>200) white=x;
                }
            if(image.GetPixel(0,0).A!=0 || gold==0 || white<=gold || white>=image.Width-6*scale)
                throw new Exception("startup notice layout at "+scale);
        }
#endif
        if(Native.Supported(640,480) || Native.Supported(800,1200) ||
            !Native.Supported(1280,720) || !Native.Supported(3840,2160)) throw new Exception("size");
        if(Diagnostics.MissingFile(".", "dummy/missing.component")!="missing.component")
            throw new Exception("path");
        var d=new Diagnostics();
        Expect(d,"加载");
        d.Loading="正在启动识别进程";
        Expect(d,"正在启动识别进程");
        d.Error="缺少组件  python.exe";
        Expect(d,"python.exe");
        d.Error=null;d.Icons="2709";d.State=State("0");
        Expect(d,"等待游戏");
        d.Game=Diagnostics.Window.Minimized;Expect(d,"恢复");
        d.Game=Diagnostics.Window.Unsupported;Expect(d,"尺寸");
        d.Game=Diagnostics.Window.Background;d.Width=2560;d.Height=1440;
        Expect(d,"首次");
        d.Seen=DateTime.Today.AddHours(14).AddMinutes(26).AddSeconds(8).ToUniversalTime();
        d.Mode='-';Expect(d,"未匹配");
        d.Mode='N';Expect(d,"库存");
        d.Mode='B';Expect(d,"未识别");
        d.Labels=32;Expect(d,"成功");
        if(!d.Advice.Contains("窗口") || d.Advice.Contains("无边框")) throw new Exception("display mode");
        if(d.Values().Length!=Diagnostics.Names.Length || d.CopyText().Contains("启动计时")
            || d.CopyText().Contains("首批识别")) throw new Exception("diagnostic fields");
        if(!d.Success || !d.WindowText.Contains("后台") || !d.MenuText.Contains("32 个标签")
            || !d.CopyText().Contains("16 种种子")) throw new Exception("last good frame");
        if(args.Length==1) {
            using(var dialog=new SelfCheck(delegate {return d;}))
            using(var panel=new Panel{BackColor=dialog.BackColor,ForeColor=dialog.ForeColor,
                                      Size=dialog.ClientSize,Font=dialog.Font})
            using(var image=new Bitmap(panel.Width,panel.Height)) {
                // Render the client area without showing a window or stealing focus.
                while(dialog.Controls.Count>0) panel.Controls.Add(dialog.Controls[0]);
                panel.CreateControl();
                panel.PerformLayout();
                panel.DrawToBitmap(image,panel.ClientRectangle);
                image.Save(args[0],System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        d.Paused=true;Expect(d,"暂停");
        d.Paused=false;d.Hover=true;Expect(d,"指向");
        d.Hover=false;d.ReadFailed=true;Expect(d,"读取");
        d.ReadFailed=false;d.Black=true;Expect(d,"黑色");
        d.Black=false;d.LayerFailed=true;Expect(d,"显示浮窗");
        d.LayerFailed=false;d.State=State("1");Expect(d,"未保存");
        d.State=State("2");Expect(d,"组件异常");
        d.State=State("4");d.Keys="Ctrl+F";Expect(d,"快捷键");
        if(!d.CopyText().Contains("已加载") || d.Success) throw new Exception("OCR");
        d.Game=Diagnostics.Window.Missing;Expect(d,"等待游戏");
        Console.WriteLine("Diagnostics tests passed");
    }
}
