// MaaPetit-Labels — transparent, passive inventory viewer, AGPL-3.0-only.
// Build with the .NET Framework 4.x compiler. No game input or memory access.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

#if PORTABLE
[assembly: System.Reflection.AssemblyTitle("星布谷地 · 物品名浮窗")]
[assembly: System.Reflection.AssemblyProduct("PetitLabels")]
[assembly: System.Reflection.AssemblyVersion("0.3.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.3.0.3")]
[assembly: System.Reflection.AssemblyInformationalVersion("0.3.0")]
#endif

static class Native {
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int l,t,r,b; }
    [StructLayout(LayoutKind.Sequential,Pack=1)] public struct Blend { public byte op,flags,alpha,format; }
    [StructLayout(LayoutKind.Sequential)] public struct Header {
        public int size,w,h;
        public ushort planes,bits;
        public int compression,bytes,x,y,colors,important;
    }
    [DllImport("user32")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32")] public static extern bool SetProcessDPIAware();
    [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string cls,string name);
    [DllImport("user32")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32",CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h,StringBuilder text,int size);
    [DllImport("user32",CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h,StringBuilder text,int size);
    [DllImport("user32")] public static extern bool GetClientRect(IntPtr h,out Rect rect);
    [DllImport("user32")] public static extern bool ClientToScreen(IntPtr h,ref Point p);
    [DllImport("user32")] public static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32")] public static extern int ReleaseDC(IntPtr h,IntPtr dc);
    [DllImport("user32")] public static extern bool RegisterHotKey(IntPtr h,int id,int mods,int key);
    [DllImport("user32")] public static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32")] public static extern bool PostMessage(IntPtr h,int msg,IntPtr wp,IntPtr lp);
    [DllImport("user32")] public static extern bool UpdateLayeredWindow(IntPtr h,IntPtr dest,ref Point pos,ref Size size,IntPtr src,ref Point origin,int key,ref Blend blend,int flags);
    [DllImport("user32")] public static extern bool SetWindowPos(IntPtr h,IntPtr z,int x,int y,int w,int k,uint flags);
    [DllImport("gdi32")] public static extern IntPtr CreateCompatibleDC(IntPtr h);
    [DllImport("gdi32")] public static extern IntPtr CreateDIBSection(IntPtr dc,ref Header hdr,uint type,out IntPtr data,IntPtr section,uint offset);
    [DllImport("gdi32")] public static extern IntPtr SelectObject(IntPtr h,IntPtr o);
    [DllImport("gdi32")] public static extern bool DeleteObject(IntPtr h);
    [DllImport("gdi32")] public static extern bool DeleteDC(IntPtr h);
    [DllImport("gdi32")] public static extern int SetStretchBltMode(IntPtr h,int mode);
    [DllImport("gdi32")] public static extern bool SetBrushOrgEx(IntPtr h,int x,int y,IntPtr old);
    [DllImport("gdi32")] public static extern bool GdiFlush();
    [DllImport("gdi32")] public static extern bool BitBlt(IntPtr d,int x,int y,int w,int h,IntPtr s,int sx,int sy,uint rop);
    [DllImport("gdi32")] public static extern bool StretchBlt(IntPtr d,int x,int y,int w,int h,IntPtr s,int sx,int sy,int sw,int sh,uint rop);

    public static bool Supported(int width,int height) {
        if(height<540 || width<800) return false;
        int w=(int)Math.Round(720.0*width/height);
        return w>=880 && w<=3840;
    }
    public static Rectangle Game() {
        IntPtr unused;
        return Game(out unused);
    }
    public static Rectangle Game(out IntPtr h) {
        h=GetForegroundWindow();
        if(h==IntPtr.Zero) return Rectangle.Empty;
        var text=new StringBuilder(128);
        GetWindowText(h,text,text.Capacity);
        if(text.ToString()!="星布谷地" && text.ToString()!="Petit Planet") return Rectangle.Empty;
        GetClassName(h,text,text.Capacity);
        if(text.ToString()!="UnityWndClass") return Rectangle.Empty;
        Rect r; Point pt=Point.Empty;
        if(!GetClientRect(h,out r)||!ClientToScreen(h,ref pt)||!Supported(r.r,r.b)) return Rectangle.Empty;
        return new Rectangle(pt.X,pt.Y,r.r,r.b);
    }
}

sealed class Item {
    public int X,Y;
    public string Name;
    public Color Tint=Color.Empty;
    public bool Matches(string query) {
        return !String.IsNullOrEmpty(query) && Name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
    }
    // Compare to the last painted pixels, never to an accumulated offset.
    // A changed row, tint, hover, search HUD or layout needs a new drawing.
    public static bool Translation(List<Item> drawn,List<Item> items,char mode,out Point offset) {
        offset=Point.Empty;
        if(drawn==null || drawn.Count!=items.Count || items.Count==0 || (mode!='E' && mode!='S')) return false;
        int dx=items[0].X-drawn[0].X,dy=items[0].Y-drawn[0].Y;
        if(mode=='S'?dy!=0:dx!=0) return false;
        for(int i=0;i<items.Count;i++) {
            Item a=items[i],b=drawn[i];
            if(a.Name!=b.Name || a.Tint!=b.Tint || a.X-b.X!=dx || a.Y-b.Y!=dy) return false;
        }
        offset=new Point(dx,dy);
        return true;
    }
    public static List<Item> Parse(string result) {
        var items=new List<Item>();
        var parts=result.Split('|');
        for(int i=1;i<parts.Length;i++) {
            var s=parts[i].Split(new char[]{','},3);
            if(s.Length!=3) continue;
            var tag=new Item{X=int.Parse(s[0]),Y=int.Parse(s[1]),Name=s[2]};
            if(tag.Name.Length>8 && tag.Name[0]=='#' && tag.Name[7]==':') {
                tag.Tint=ColorTranslator.FromHtml(tag.Name.Substring(0,7));
                tag.Name=tag.Name.Substring(8);
            }
            items.Add(tag);
        }
        return items;
    }
}

sealed class Health {
    public readonly bool StorageError,OcrError,OcrLoaded,Black;
    public readonly int Items,Seeds;
    public Health(string[] fields,int at) {
        int flags=int.Parse(fields[at]);
        StorageError=(flags&1)!=0;OcrError=(flags&2)!=0;
        OcrLoaded=(flags&4)!=0;Black=(flags&8)!=0;
        Items=int.Parse(fields[at+1]);Seeds=int.Parse(fields[at+2]);
    }
}

// Most screens use a 720-unit viewport. A taller bag keeps circular slots
// at the width-based scale and reveals extra rows above its bottom toolbar.
// Foreground checks always compare the actual client rectangle.
struct Viewport {
    public readonly Rectangle Bounds;
    public readonly bool Stretch,TallBag;
    public double ScaleX {get {return Stretch||TallBag?Bounds.Width/1280.0:Bounds.Height/720.0;}}
    public double ScaleY {get {return TallBag?ScaleX:Bounds.Height/720.0;}}
    public int Width {get {return Stretch||TallBag?1280:(int)Math.Round(Bounds.Width/ScaleX);}}
    public int Height {get {return TallBag?(int)Math.Round(Bounds.Height/ScaleY):720;}}
    public bool Hit(Point cursor,Item item,int radius) {
        return Math.Abs((cursor.X-Bounds.Left)/ScaleX-item.X)<radius &&
               Math.Abs((cursor.Y-Bounds.Top)/ScaleY-item.Y)<radius;
    }
    public Viewport(Rectangle bounds,bool stretch=false,bool tallBag=false) {
        Bounds=bounds;Stretch=stretch;TallBag=tallBag;
    }

    public static Viewport[] Options(Rectangle client) {
        var native=new Viewport(client);
        // Preserve the existing capture path, including rounded client edges.
        if(Math.Abs(native.Width-1280)<=5) return new[]{native};
        int width=Math.Min(client.Width,(int)Math.Round(client.Height*16.0/9));
        int height=Math.Min(client.Height,(int)Math.Round(client.Width*9.0/16));
        var fit=new Rectangle(client.Left+(client.Width-width)/2,
                              client.Top+(client.Height-height)/2,width,height);
        var options=new List<Viewport>{native,new Viewport(fit)};
        if(height<client.Height) {
            // Some games pin width-scaled controls to the bottom edge.
            fit.Y=client.Bottom-height;
            options.Add(new Viewport(fit));
            // The gardening shop can instead be aligned with the header.
            fit.Y=client.Top;
            options.Add(new Viewport(fit));
            options.Add(new Viewport(client,tallBag:true));
        }
        options.Add(new Viewport(client,true));
        return options.ToArray();
    }
}

// Probe the toolbar and purchase dialogue. The full grid is sampled only
// after detecting a supported toolbar, excluding the bottom 20 units.
sealed class Reader : IDisposable {
    Process worker;
    bool timedOut;
    Stream input;
    Bitmap crop,dialogue;
    public Health State;
    public bool Exited {get {return worker.HasExited;}}
    char mode='-';
    Rectangle client;
    Viewport[] options;
    int option;
    public Viewport View {get {return options[option];}}
    byte[] payload;
    public string Count;
    readonly Surface scratch;
    public Reader(string home,bool offline,Surface shared,Action onStarted=null) {
        scratch=shared;
        string file=Path.Combine(home,"python","python.exe");
        var info=new ProcessStartInfo(file,"-B -I -X utf8 -u \""+Path.Combine(Program.Here,"recognizer.py")+"\"");
        if(offline) info.Arguments+=" --offline";
        info.WorkingDirectory=Program.Here;
        info.CreateNoWindow=true;
        info.UseShellExecute=false;
        info.RedirectStandardInput=true;
        info.RedirectStandardOutput=true;
        info.RedirectStandardError=true;
        info.StandardOutputEncoding=Encoding.UTF8;
        info.StandardErrorEncoding=Encoding.UTF8;
        info.EnvironmentVariables["OPENBLAS_NUM_THREADS"]="1";
        info.EnvironmentVariables["OMP_NUM_THREADS"]="1";
        worker=Process.Start(info);
        if(onStarted!=null) onStarted();
        input=worker.StandardInput.BaseStream;
        try {
            string[] status=Answer().Split(' ');
            if(status.Length!=5 || status[0]!="READY5") throw new InvalidDataException("识别器版本不匹配，请完整解压新版本。");
            Count=int.Parse(status[1]).ToString();
            State=new Health(status,2);
        } catch { Dispose(); throw; }
    }
    string Answer() {
        var task=worker.StandardOutput.ReadLineAsync();
        if(!task.Wait(15000)) {
            timedOut=true;
            throw new TimeoutException("等待图标识别超时，请重新启动。");
        }
        string result=task.Result;
        if(result!=null) return result;
        string error=worker.StandardError.ReadToEnd().Trim();
        if(error.Length>400) error=error.Substring(error.Length-400);
        throw new Exception("识别器已停止。\n"+error);
    }
    // Box average over every source pixel at exactly 3x scale.
    static unsafe bool Reduce3(Surface frame, byte[] buffer, int start, int width, int height) {
        int stride=frame.Image.Width;
        if(frame.Bits==IntPtr.Zero || width<1 || height<1 || stride<3*width || frame.Image.Height<3*height ||
           start<0 || (long)start+4L*width*height>buffer.Length) throw new ArgumentOutOfRangeException();
        // Red/blue sums fit in 12 bits each. Subtraction cancels the carries
        // from blue and the unused alpha channel never reaches the green sum.
        uint changed=0;
        uint* a=(uint*)frame.Bits;
        fixed(byte* dst=&buffer[start]) {
            uint* outp=(uint*)dst;
            for(int y=0;y<height;y++,a+=stride*3-width*3) {
                uint* b=a+stride;
                uint* c=b+stride;
                uint* stop=outp+width;
                while(outp<stop) {
                    const uint mask=0xff00ff;
                    uint sum=a[0]+a[1]+a[2]+b[0]+b[1]+b[2]+c[0]+c[1]+c[2];
                    uint rb=(a[0]&mask)+(a[1]&mask)+(a[2]&mask)+(b[0]&mask)+(b[1]&mask)+(b[2]&mask)+(c[0]&mask)+(c[1]&mask)+(c[2]&mask);
                    uint g=((sum-rb)>>8)&4095;
                    uint value=((rb&4095)+4)/9 | (((g+4)/9)<<8) | ((((rb>>16)+4)/9)<<16);
                    changed|=*outp^value;
                    *outp++=value;
                    a+=3;b+=3;c+=3;
                }
            }
        }
        return changed==0;
    }
    static readonly byte[] RepeatFrame={0,0,0,0,2,0,0,0};
    bool canRepeat;
    string verified;
    long reuseUntil;
    [DllImport("msvcrt.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern unsafe int memcmp(IntPtr src,byte* dst,UIntPtr length);
    unsafe bool Copy(Bitmap dest,Rectangle area,IntPtr src,Bitmap sample,int at) {
        using(var g=Graphics.FromImage(dest)) {
            if(sample==null) {
                var dc=g.GetHdc();
                try {
                    Native.SetStretchBltMode(dc,4);
                    Native.SetBrushOrgEx(dc,0,0,IntPtr.Zero);
                    if(!Native.StretchBlt(dc,0,0,dest.Width,dest.Height,src,area.X,area.Y,area.Width,area.Height,0x00CC0020))
                        throw new System.ComponentModel.Win32Exception();
                } finally {g.ReleaseHdc(dc);}
            } else {
                g.InterpolationMode=InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode=PixelOffsetMode.Half;
                g.DrawImage(sample,new Rectangle(0,0,dest.Width,dest.Height),area,GraphicsUnit.Pixel);
            }
        }
        var lockData=dest.LockBits(new Rectangle(0,0,dest.Width,dest.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
        try {
            int size=checked(dest.Width*dest.Height*4);
            if(lockData.Stride!=dest.Width*4 || at<0 || size>payload.Length-at)
                throw new InvalidOperationException("Invalid capture dimensions");
            if(canRepeat) {
                fixed(byte* ptr=&payload[at]) {
                    if(memcmp(lockData.Scan0,ptr,(UIntPtr)size)==0) return true;
                }
            }
            Marshal.Copy(lockData.Scan0,payload,at,size);
            return false;
        }
        finally {dest.UnlockBits(lockData);}
    }
    public void Reset() {mode='-';canRepeat=false;option=0;}
#if PORTABLE
    public FlowerStock Flowers {get;private set;}
    public void SetFlowerScan(bool enable) {
        input.Write(new byte[]{0,0,0,0,(byte)(enable?3:4),0,0,0},0,8);
        input.Flush();
        string response=Answer();
        if(enable ? !response.StartsWith("FLOWERS ") : response!="OFF") throw new InvalidDataException();
        Flowers=enable?new FlowerStock(response.Substring(8)):null;
        verified=null;
    }
#endif
    public string PreviewCounts() {
        input.Write(new byte[]{0,0,0,0,1,0,0,0},0,8);
        input.Flush();
        return Answer();
    }
    public void ClearCollection() {
        Reset();
        input.Write(new byte[8],0,8);
        input.Flush();
        var response=Answer().Split(' ');
        if(response.Length!=4 || response[0]!="CLEARED") throw new InvalidDataException();
        State=new Health(response,1);
    }
    bool Capture(Rectangle box,Bitmap sample) {
        if(sample==null) {
            var screen=Native.GetDC(IntPtr.Zero);
            if(screen==IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            try {return CapturePixels(box,screen);}
            finally {Native.ReleaseDC(IntPtr.Zero,screen);}
        }
        // Replay the exact capture path against an in-memory DC. Passing
        // screenshots straight to DrawImage used to hide HALFTONE artefacts.
        var bitmap=sample.GetHbitmap();
        var dc=Native.CreateCompatibleDC(IntPtr.Zero);
        var old=Native.SelectObject(dc,bitmap);
        try {
            if(dc==IntPtr.Zero || old==IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            return CapturePixels(box,dc);
        } finally {
            if(old!=IntPtr.Zero) Native.SelectObject(dc,old);
            if(dc!=IntPtr.Zero) Native.DeleteDC(dc);
            Native.DeleteObject(bitmap);
        }
    }
    bool CapturePixels(Rectangle box,IntPtr src) {
        var view=View;
        double s=view.ScaleY,sx=view.ScaleX;
        int w=view.Width,bottom=view.Height-20;
        if(w<880 || w>3840) throw new Exception("请选择横屏游戏截图。");
        int width=mode=='-'?280:mode=='B'?430:mode=='N'?700:w;
        int top=mode=='-'?110:mode=='S'?485:mode=='B'?46:mode=='G'?700:mode=='N'?75:200;
        // The tall probe only needs the category strip and bottom lens.
        if(view.TallBag && mode=='-') width=112;
        bool shop=!view.TallBag && (mode=='-'||mode=='G');
        int at=8+4*width*(bottom-top),length=at+(shop?574*175*4:0);
        if(payload==null||payload.Length!=length) {payload=new byte[length];canRepeat=false;}
        bool repeated=false;
        if(shop && dialogue==null) dialogue=new Bitmap(574,175,PixelFormat.Format32bppRgb);
        // One screen read into the same DIB used to upload the transparent
        // layer. Windows retains the published layer until the next upload.
        bool full=(mode=='S'||mode=='E') && box.Height==2160 && box.Width==3840;
        if(!full && top<bottom && (crop==null||crop.Width!=width||crop.Height!=bottom-top)) {
            if(crop!=null) crop.Dispose();
            crop=new Bitmap(width,bottom-top,PixelFormat.Format32bppRgb);
        }
        Buffer.BlockCopy(BitConverter.GetBytes(view.TallBag?view.Height:w),0,payload,0,4);
        // '+' carries the same probe pixels, with extra layout validation.
        char request=mode=='-' && options.Length>1?'+':mode;
        // P/b encode a width-normalised bag. The header carries height.
        if(view.TallBag) request=mode=='-'?'P':'b';
        Buffer.BlockCopy(BitConverter.GetBytes((int)request),0,payload,4,4);
        var area=Rectangle.FromLTRB(width==w?box.Left:box.Right-(int)Math.Round(width*sx),
            box.Top+(int)Math.Round(top*s),box.Right,box.Top+(int)Math.Round(bottom*s));
        if(full || mode=='B') {
            lock(scratch) {
                var display=Paint.Region(View,mode);
                scratch.Reserve(new Size(Math.Max(area.Width,display.Width),Math.Max(area.Height,display.Height)));
                if(!Native.BitBlt(scratch.DC,0,0,area.Width,area.Height,src,area.Left,area.Top,0x00CC0020)
                    || !Native.GdiFlush()) throw new System.ComponentModel.Win32Exception();
                if(full) repeated=Reduce3(scratch,payload,8,width,bottom-top) && canRepeat;
                else {
                    // The 8px count glyphs break up under GDI HALFTONE.
                    // Filter the native crop once, ignoring the DC's alpha byte.
                    using(var pixels=new Bitmap(area.Width,area.Height,scratch.Image.Width*4,
                                                PixelFormat.Format32bppRgb,scratch.Bits))
                        repeated=Copy(crop,new Rectangle(Point.Empty,area.Size),IntPtr.Zero,pixels,8);
                }
            }
        } else if(top<bottom) repeated=Copy(crop,area,src,null,8) && !shop;
        if(shop) {
            var bubble=Rectangle.FromLTRB(box.Left+(int)Math.Round((w/2-287)*sx),box.Top+(int)Math.Round(480*s),
                box.Left+(int)Math.Round((w/2+287)*sx),box.Top+(int)Math.Round(655*s));
            Copy(dialogue,bubble,src,null,at);
        }
        return repeated;
    }
    string Exchange(Rectangle box,Bitmap sample) {
        bool repeated=Capture(box,sample);
        // Equality covers every normalised pixel, including controls and
        // quantities. The worker still runs its inventory stability checks.
        if(repeated && verified!=null && Stopwatch.GetTimestamp()<reuseUntil)
            return verified;
        var message=repeated?RepeatFrame:payload;
        long sent=Stopwatch.GetTimestamp();
        input.Write(message,0,message.Length);
        input.Flush();
        string line=Answer();
#if PORTABLE
        if(Flowers!=null) {
            int split=line.IndexOf('\t');
            if(split>=0) {
                Flowers=new FlowerStock(Flowers,line.Substring(split+1));
                line=line.Substring(0,split);
            }
        }
#endif
        if(line.StartsWith("@")) {
            var fields=line.Substring(1).Split(new[]{' '},4);
            State=new Health(fields,0);
            line=fields[3];
        }
        bool sampled=line.StartsWith("=");
        if(sampled) line=line.Substring(1);
        canRepeat=(mode=='E'||mode=='S'||mode=='B') && line[0]==mode && line.Length>1;
        // Keep the next quantity reading on schedule (130 ms). Never skip
        // a changed pixel, an incomplete grid or a pending error.
        verified=canRepeat && sampled && !State.OcrError && !State.StorageError?line:null;
        reuseUntil=sent+Stopwatch.Frequency/9;
        return line;
    }
    public string Read(Rectangle box, Bitmap sample) {
        if(client!=box || options==null) {
            Reset();
            client=box;
            options=Viewport.Options(box);
        }
        if(options.Length==1) return ReadView(sample);

        // While idle, rotate through toolbar probes at the normal idle rate.
        // Keep a confirmed mapping until the toolbar disappears. Offline
        // replay has just one frame so try the alternatives immediately.
        int attempts=sample==null?1:options.Length;
        do {
            bool probing=mode=='-';
            string line=ReadView(sample);
            // A dialogue with the right colours can be at the wrong scale.
            // Continue probing until the NPC and item text also match.
            if(mode!='-' && !(mode=='G' && line.Length==1)) return line;
            mode='-';
            canRepeat=false;
            // On a page change try the last working layout first.
            // Test the variable-height bag just before the stretched
            // fallback, on the same live tick. Never squeeze a real bag.
            if(probing && View.TallBag && sample==null) {
                if(Native.Game()!=client) {Reset();return "-";}
                attempts++;
            }
            if(probing) option=(option+1)%options.Length;
            else if(sample!=null) attempts++;
        } while(--attempts>0);
        return "-";
    }
    string ReadView(Bitmap sample) {
        var box=View.Bounds;
        bool probe=mode=='-';
        string line=Exchange(box,sample);
        mode=line[0];
        if(probe && mode!='-' && mode!='G') {
            if(sample==null && Native.Game()!=client) {Reset();return "-";}
            line=Exchange(box,sample);
            mode=line[0];
        }
        return line;
    }
    public void Dispose() {
        // EOF ends the worker's request loop. A slow process teardown must
        // not turn a completed read into an error or mask a startup failure.
        try {if(input!=null) input.Close();} catch(IOException) {}
        if(worker!=null) {
            try {
                if(timedOut && !worker.WaitForExit(1500)) worker.Kill();
            } catch(InvalidOperationException) {}
            catch(System.ComponentModel.Win32Exception) {}
            finally {worker.Dispose();}
        }
        if(crop!=null) crop.Dispose();
        if(dialogue!=null) dialogue.Dispose();
    }
}

// Retain a single premultiplied surface for the active layout. Compositing
// a new frame never allocates or copies a full 4K backing bitmap.
sealed class Surface : IDisposable {
    public IntPtr DC,Bits;
    public void Reserve(Size size) {
        if(Image==null || size.Width>Image.Width || size.Height>Image.Height ||
           (long)Image.Width*Image.Height>2L*size.Width*size.Height)
            Ensure(size);
    }
    public Bitmap Image;
    IntPtr dib,old;
    public void Ensure(Size size) {
        if(Image!=null && Image.Size==size) return;
        Dispose();
        var header=new Native.Header{size=40,w=size.Width,h=-size.Height,planes=1,bits=32};
        DC=Native.CreateCompatibleDC(IntPtr.Zero);
        IntPtr data;
        dib=Native.CreateDIBSection(DC,ref header,0,out data,IntPtr.Zero,0);
        if(dib==IntPtr.Zero) {Dispose();throw new System.ComponentModel.Win32Exception();}
        old=Native.SelectObject(DC,dib);
        Bits=data;
        Image=new Bitmap(size.Width,size.Height,size.Width*4,PixelFormat.Format32bppPArgb,data);
    }
    public void Dispose() {
        Bits=IntPtr.Zero;
        if(Image!=null) {Image.Dispose();Image=null;}
        if(old!=IntPtr.Zero) {Native.SelectObject(DC,old);old=IntPtr.Zero;}
        if(dib!=IntPtr.Zero) {Native.DeleteObject(dib);dib=IntPtr.Zero;}
        if(DC!=IntPtr.Zero) {Native.DeleteDC(DC);DC=IntPtr.Zero;}
    }
}

static class Paint {
    public static GraphicsPath Round(float x,float y,float w,float h,float r) {
        var p=new GraphicsPath(); float d=2*r;
        p.AddArc(x,y,d,d,180,90); p.AddArc(x+w-d,y,d,d,270,90);
        p.AddArc(x+w-d,y+h-d,d,d,0,90); p.AddArc(x,y+h-d,d,d,90,90);
        p.CloseFigure();return p;
    }
    public static Rectangle Region(Viewport view,char mode,bool searching=false) {
        var box=view.Bounds;
        float s=(float)view.ScaleY, sx=(float)view.ScaleX;
        if(mode=='B') return new Rectangle(box.Right-(int)Math.Ceiling(435*sx),box.Top,(int)Math.Ceiling(435*sx),(int)Math.Ceiling((view.Height-78)*s));
        if(mode=='G') return new Rectangle(box.Left+box.Width/2-(int)(302*sx),box.Top+(int)(475*s),(int)(604*sx),(int)(198*s));
        if(mode=='N') return new Rectangle(box.Right-(int)Math.Ceiling(700*sx),box.Top+(int)(130*s),(int)Math.Ceiling(700*sx),(int)(570*s));
        int y=(int)((searching?(mode=='E'?155:440):(mode=='E'?292:569))*s);
        return new Rectangle(box.Left,box.Top+y,box.Width,box.Height-y);
    }
    public static void Render(Surface surface,Viewport view,Rectangle region,string result,int hover,bool single,string query="",bool splitSearch=false) {
        var box=view.Bounds;
        char mode=result[0];
        var list=Item.Parse(result);
        bool shop=mode=='G'||mode=='N';
        bool search=(mode=='S'||mode=='E') && !String.IsNullOrWhiteSpace(query);
        if(shop || search) single=false;
        float s=(float)view.ScaleY;
        surface.Reserve(region.Size);
        using(var g=Graphics.FromImage(surface.Image))
        using(var format=new StringFormat(StringFormat.GenericTypographic)) {
            g.Clear(Color.Transparent);
            format.Alignment=StringAlignment.Center;
            format.LineAlignment=StringAlignment.Center;
            format.FormatFlags|=StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.TranslateTransform(box.Left-region.Left,box.Top-region.Top);
            if(search) {
                int hits=list.FindAll(t=>t.Matches(query)).Count;
                string summary="查找  "+query+"   ·   本屏 "+hits+" 个    Ctrl+F";
                float cy=(mode=='S'?461:176)*s;
                using(var font=new Font("Microsoft YaHei UI",12*s,FontStyle.Bold,GraphicsUnit.Pixel))
                using(var bg=new SolidBrush(Color.FromArgb(235,36,46,47)))
                using(var ink=new SolidBrush(Color.FromArgb(255,226,122))) {
                    float width=g.MeasureString(summary,font,900,format).Width+32*s;
                    float center=box.Width/2;
                    if(splitSearch) center=Math.Min(box.Width*.75f,box.Width-width/2-2*s);
                    using(var pill=Round(center-width/2,cy-12*s,width,24*s,12*s))
                        g.FillPath(bg,pill);
                    g.DrawString(summary,font,ink,new PointF(center,cy),format);
                }
            }
            for(int i=0;i<list.Count;i++) {
                bool active=i==hover;
                if(single && !active) continue;
                Item tag=list[i];
                bool hit=search && tag.Matches(query);
                float h=mode=='N'?19:shop?23:single?20:(mode=='B'?13:mode=='S'?18:14);
                float max=mode=='N'?119:shop?180:single?164:(mode=='B'?66:83);
                float center=tag.X;
                if(view.Stretch) {
                    float ratio=box.Width/(1280f*s);
                    center*=ratio;
                    max*=Math.Min(1f,ratio);
                }
                float y=shop?tag.Y:tag.Y-(mode=='B'?34.2f:mode=='S'?54:43.5f);
                float ideal=mode=='N'?12.5f:shop?15:single?13.5f:(mode=='B'?10:mode=='S'?11.5f:10.5f);
                string text=tag.Name;
                if(!single && text.StartsWith("创想卡·")) text="卡·"+text.Substring(4);
                float size=Math.Min(ideal,(max-5)/Math.Max(text.Length,1));
                using(var font=new Font("Microsoft YaHei UI",size*s,FontStyle.Bold,GraphicsUnit.Pixel)) {
                    float width=Math.Min(max,Math.Max(27,g.MeasureString(text,font,1000,format).Width/s+7));
                    center=Math.Min((box.Width/s)-width/2-1,Math.Max(width/2+1,center));
                    float left=(center-width/2)*s,top=(y-h/2)*s;
                    Color bg=active?Color.FromArgb(253,255,218,116):Color.FromArgb(239,43,47,43);
                    Color fg=active?Color.FromArgb(65,44,25):Color.FromArgb(255,250,227);
                    if(shop) {
                        bg=Color.FromArgb(255,26,89,83);
                        fg=Color.FromArgb(255,253,220);
                    } else if(hit) {
                        bg=Color.FromArgb(255,224,82);
                        fg=Color.FromArgb(53,39,18);
                    } else if(search && !active) {
                        fg=Color.FromArgb(175,231,231,220);
                    }
                    if(!tag.Tint.IsEmpty) {
                        bg=tag.Tint;
                        fg=(bg.R*299+bg.G*587+bg.B*114)>143000 ? Color.FromArgb(33,30,33):Color.White;
                    }
                    if(hit || (active && !tag.Tint.IsEmpty)) {
                        using(var frame=Round(left-1.1f*s,top-1.1f*s,(width+2.2f)*s,(h+2.2f)*s,h*.48f*s))
                        using(var halo=new Pen(Color.FromArgb(255,56,39,18),3.9f*s))
                        using(var gold=new Pen(Color.FromArgb(255,240,92),2.0f*s)) {
                            g.DrawPath(halo,frame);g.DrawPath(gold,frame);
                        }
                        if(hit) {
                            // Keep the centre and quantity free of overlay ink.
                            float yy=top+(h+6)*s,xx=center*s;
                            using(var arrow=new SolidBrush(Color.FromArgb(255,238,92)))
                                g.FillPolygon(arrow,new[]{new PointF(xx-5*s,yy),new PointF(xx+5*s,yy),new PointF(xx,yy+5*s)});
                        }
                    }
                    using(var shadow=Round(left,top+s,width*s,h*s,h*.42f*s))
                    using(var path=Round(left,top,width*s,h*s,h*.42f*s))
                    using(var dark=new SolidBrush(Color.FromArgb(64,28,21,12)))
                    using(var fill=new SolidBrush(bg))
                    using(var border=new Pen(active?Color.FromArgb(245,255,244,192):Color.FromArgb(126,217,201,149),Math.Max(.7f,.52f*s)))
                    using(var ink=new SolidBrush(fg)) {
                        g.FillPath(dark,shadow);g.FillPath(fill,path);g.DrawPath(border,path);
                        g.DrawString(text,font,ink,new PointF(center*s,(y-.15f)*s),format);
                    }
                }
            }
        }
    }
}

sealed class Finder : Form {
    readonly TextBox field;
    readonly Label count;
    public event Action<string> Changed;
    public event Action<bool> Finished;
    public Finder(Rectangle box,string query) {
        FormBorderStyle=FormBorderStyle.None;
        ShowInTaskbar=false;TopMost=true;
        AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.Manual;
        BackColor=Color.FromArgb(39,49,47);
        ForeColor=Color.FromArgb(255,244,211);
        float s=Math.Max(1,Math.Min(2.5f,box.Height/850f));
        Font=new Font("Microsoft YaHei UI",13*s,FontStyle.Regular,GraphicsUnit.Pixel);
        SetBounds(box.Left+box.Width/2-(int)(196*s),box.Top+(int)(box.Height*.105),
            (int)(392*s),(int)(88*s));
        Controls.Add(new Label{Text="查找物品",AutoSize=true,Location=new Point((int)(14*s),(int)(18*s))});
        field=new TextBox{Text=query,MaxLength=20,ImeMode=ImeMode.On,
            BackColor=Color.FromArgb(250,249,237),ForeColor=Color.FromArgb(39,49,47),
            Font=new Font("Microsoft YaHei UI",16*s,FontStyle.Regular,GraphicsUnit.Pixel),
            Location=new Point((int)(83*s),(int)(12*s)),Width=(int)(206*s)};
        Controls.Add(field);
        count=new Label{AutoSize=true,ForeColor=Color.FromArgb(255,222,97),
            Location=new Point((int)(301*s),(int)(18*s))};
        Controls.Add(count);
        Controls.Add(new Label{Text="仅搜当前画面    Enter  保留高亮    Esc  清除并关闭",
            AutoSize=true,Location=new Point((int)(14*s),(int)(55*s))});
        field.TextChanged+=delegate {if(Changed!=null) Changed(field.Text.Trim());};
        Shown+=delegate {field.Focus();field.SelectAll();};
    }
    public void UpdateCount(string result,string query) {
        count.Text=query==""?"输入名称":Item.Parse(result).FindAll(t=>t.Matches(query)).Count+" 个匹配";
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys key) {
        if(key==Keys.Escape||key==Keys.Enter) {
            if(Finished!=null) Finished(key==Keys.Escape);
            return true;
        }
        if(key==(Keys.Control|Keys.F)) {field.SelectAll();return true;}
        return base.ProcessCmdKey(ref msg,key);
    }
}

// The shell may change the z-order when a fullscreen window is activated.
// Check the actual window, even if the text and position did not change.
static class DisplayLayer {
    const int ExStyle=-20, Topmost=0x8, NoActivate=4, HideWindow=0;
    const uint KeepSize=0x1, KeepFocus=0x10, Show=0x40, KeepOwner=0x200;
    [DllImport("user32")] static extern int GetWindowLongW(IntPtr h,int index);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr h,int cmd);
    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h,uint cmd);

    public static bool InFront(IntPtr h,IntPtr game) {
        if(!IsWindowVisible(h)||IsIconic(h)||(GetWindowLongW(h,ExStyle)&Topmost)==0) return false;
        // GW_HWNDPREV walks toward the top, without changing focus.
        if(game==IntPtr.Zero) return true;
        IntPtr above=h;
        for(int n=0;n<256;n++) {
            above=GetWindow(above,3);
            if(above==IntPtr.Zero) break;
            if(above==game) return false;
        }
        return true;
    }
    public static bool Present(IntPtr h,Point pos,IntPtr game) {
        if(!IsWindowVisible(h)||IsIconic(h)) ShowWindow(h,NoActivate);
        if(!Native.SetWindowPos(h,new IntPtr(-1),pos.X,pos.Y,0,0,KeepSize|KeepFocus|Show|KeepOwner))
            return false;
        return InFront(h,game);
    }
    public static void Hide(IntPtr h) {
        if(IsWindowVisible(h)) ShowWindow(h,HideWindow);
    }
}

// The default Windows sleep quantum can add an entire 15.6 ms to a
// short frame. Use one local one-shot timer, never a global timer change.
sealed class FrameClock : IDisposable {
    [DllImport("kernel32.dll",EntryPoint="CreateWaitableTimerExW",ExactSpelling=true)]
    static extern SafeWaitHandle CreateTimer(IntPtr security,IntPtr name,uint flags,uint access);
    [DllImport("kernel32.dll")]
    static extern bool SetWaitableTimer(SafeWaitHandle timer,ref long due,int period,IntPtr completion,IntPtr state,bool resume);
    [DllImport("kernel32.dll")]
    static extern uint WaitForSingleObject(SafeWaitHandle timer,uint timeout);
    readonly SafeWaitHandle timer;
    public FrameClock() {
        try {timer=CreateTimer(IntPtr.Zero,IntPtr.Zero,2,0x100002);}
        catch(EntryPointNotFoundException) {timer=null;}
    }
    public void Delay(double ms) {
        if(ms<=0) return;
        if(timer!=null && !timer.IsInvalid) {
            long due=-Math.Max(1L,(long)(ms*10000));
            if(SetWaitableTimer(timer,ref due,0,IntPtr.Zero,IntPtr.Zero,false)) {
                WaitForSingleObject(timer,(uint)Math.Ceiling(ms)+10);
                return;
            }
        }
        Thread.Sleep((int)Math.Ceiling(ms));
    }
    public void Dispose() {if(timer!=null) timer.Dispose();}
}

// Build this snapshot only when the user asks. Clicking the tray normally
// takes focus away from the game, so retain the last foreground observation.
sealed class Diagnostics {
    public enum Window { Missing, Minimized, Hidden, Unsupported, Background, Active }
    public Window Game;
    public int Width,Height,Labels;
    public char Mode;
    public DateTime Seen;
    public bool Paused,Hover,ReadFailed,Black,LayerFailed;
    public Health State;
    public string Error,Icons,MissingExtra,Keys="";
    public string Loading="正在加载识别组件";
    public const string Repair="请退出浮窗，把新版独立版 ZIP 完整解压到新文件夹，再从里面启动。不要单独移动 exe。";
    public static string MissingFile(string root,params string[] files) {
        foreach(string file in files)
            if(!File.Exists(Path.Combine(root,file))) return Path.GetFileName(file);
        return null;
    }
    public IntPtr Locate() {
        var h=Native.FindWindow("UnityWndClass","星布谷地");
        if(h==IntPtr.Zero) h=Native.FindWindow("UnityWndClass","Petit Planet");
        Native.Rect r;
        if(h==IntPtr.Zero) Game=Window.Missing;
        else if(Native.IsIconic(h)) Game=Window.Minimized;
        else if(!Native.IsWindowVisible(h)||!Native.GetClientRect(h,out r)) Game=Window.Hidden;
        else {
            Width=r.r;Height=r.b;
            Game=!Native.Supported(Width,Height)?Window.Unsupported:
                h==Native.GetForegroundWindow()?Window.Active:Window.Background;
        }
        return h;
    }
    public string WindowText {
        get {
            string size="  ·  "+Width+" × "+Height;
            switch(Game) {
                case Window.Missing: return "未找到游戏窗口";
                case Window.Minimized: return "已找到游戏  ·  已最小化";
                case Window.Hidden: return "已找到游戏  ·  窗口不可见";
                case Window.Unsupported: return "窗口尺寸不支持"+size;
                case Window.Active: return "已找到游戏  ·  前台"+size;
                default: return "已找到游戏  ·  后台"+size;
            }
        }
    }
    public string LastText {
        get {
            if(Seen==default(DateTime)) return "尚未读取游戏画面";
            string page=Mode=='B'?"背包":Mode=='E'?"建设展开":Mode=='S'?"建设缩略":
                        Mode=='N'?"缤纷园艺":Mode=='G'?"格连对话":null;
            return Seen.ToLocalTime().ToString("HH:mm:ss")+"  ·  "+
                   (page==null?"未匹配目标界面":page+"  ·  "+Labels+" 个标签");
        }
    }
    public string Headline,Advice;
    public bool Success;
    void Show(string headline,string advice) {
        Headline=headline;Advice=advice;
    }
    public void Evaluate() {
        Success=false;
        if(Error!=null) Show(Error,Repair);
        else if(Icons==null) Show(Loading,"首次启动可能需要一些时间，进度会自动刷新。无需重复双击或重启游戏。");
        else if(Paused) Show("浮窗已暂停","右键托盘图标，点“恢复显示”，然后切回游戏打开背包。");
        else if(Game==Window.Missing) Show("等待游戏启动","请打开电脑版《星布谷地》，进入游戏后打开背包并停留两秒。浮窗会自动识别，无需重启。");
        else if(Game==Window.Minimized || Game==Window.Hidden)
            Show("等待游戏窗口恢复","请还原游戏窗口。切出全屏游戏时可能自动最小化，回到游戏会继续识别。");
        else if(Game==Window.Unsupported) Show("窗口尺寸不支持","请把游戏改成横屏，例如 1280 × 720 或 1920 × 1080，再打开背包。");
        else if(ReadFailed || Black || LayerFailed)
            Show(ReadFailed?"上次读取游戏画面失败":Black?"连续读到黑色画面":"上次显示浮窗失败",
                 "请在游戏设置中选择“窗口”，确保游戏画面无遮挡。回到背包停留两秒，再查看最近识别。");
        else if(Hover && Mode!='N' && Mode!='G')
            Show("仅显示鼠标指向的物品","把鼠标移到物品上试试。想看全部名称，请在托盘菜单取消勾选“只看指向的物品”。");
        else if(MissingExtra!=null || State.OcrError) Show("部分识别组件异常",Repair);
        else if(State.StorageError) Show("图鉴记录可能未保存","请检查系统盘剩余空间和当前账户的本地数据写入权限，再打开背包。");
        else if(Seen==default(DateTime) || Mode=='-')
            Show(Seen==default(DateTime)?"等待首次读取画面":"上次画面未匹配目标界面",
                 "请切回游戏，在有物品的背包或建设列表停留两秒。平时跑图没有标签。若仍未识别，请切换到窗口模式。");
        else if(Labels==0 && (Mode=='N'||Mode=='G')) Show("没有匹配的库存记录","先在背包中让对应物品和数量完整显示两秒，再回商店。只提示已记录的库存。");
        else if(Labels==0) Show("上次未识别到物品","请打开有物品的背包并停止滚动两秒。若仍无标签，请切换到窗口模式。");
        else if(Keys!="") Show("快捷键注册失败","可从托盘菜单切换显示。需要快捷键时，请关闭占用对应组合键的软件，再重启浮窗。");
        else {
            Success=true;
            Show("已成功识别物品","查看托盘时游戏可能退到后台，切回游戏会继续识别。看不到标签时，请把游戏显示模式改为“窗口”。");
        }
    }
    public string MenuText {
        get {
            if(Error!=null || Icons==null || Paused || ReadFailed || Black || LayerFailed) return Headline;
            return "最近  "+LastText+(Hover?"  ·  仅指向":"");
        }
    }
    public static readonly string[] Names={"游戏窗口","最近识别","显示方式","识别组件","本机图鉴","文字识别","快捷键"};
    public string[] Values() {
        bool stopped=Error!=null;
        return new[]{
            WindowText,LastText,
            stopped?"已停止":Paused?"已暂停":Hover?"只看指向的物品":"显示全部物品",
            Error??(Icons==null?"加载中":Icons+" 个图标"+(MissingExtra==null?"":"  ·  缺少 "+MissingExtra)),
            State==null?"待检查":State.Items+" 种物品，含 "+State.Seeds+" 种种子"+(State.StorageError?"  ·  读写失败":""),
            State==null?"待检查":State.OcrError?"加载或识别失败":State.OcrLoaded?"已加载":"按需加载",
            stopped?"已停用":Keys==""?"未发现冲突（Ctrl+F 仅在建设中启用）":"注册失败  "+Keys};
    }
    public string CopyText() {
        var text=new StringBuilder(Overlay.Title).AppendLine().AppendLine(Headline);
        var values=Values();
        for(int i=0;i<Names.Length;i++) text.AppendLine(Names[i]+"  "+values[i]);
        return text.Append(Advice).ToString();
    }
}

sealed class SelfCheck : Form {
    readonly Func<Diagnostics> inspect;
    readonly Label headline,advice;
    readonly Label[] rows=new Label[Diagnostics.Names.Length];
    readonly Button copy;
    readonly int unit;
    Diagnostics result;
    public SelfCheck(Func<Diagnostics> inspect) {
        this.inspect=inspect;
        Text="浮窗自检  ·  "+Overlay.Title;
        AutoScaleMode=AutoScaleMode.None;
        Font=new Font("Microsoft YaHei UI",10);
        unit=Font.Height;
        BackColor=Color.White;
        ForeColor=Color.FromArgb(32,48,56);
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=false;
        ClientSize=new Size(27*unit,22*unit);
        headline=Line(1,.65,24,2);
        headline.Font=new Font(Font.FontFamily,15,FontStyle.Bold);
        advice=Line(1,2.7,24,3.1);
        for(int i=0;i<rows.Length;i++) {
            double top=6.35+i*1.65;
            Line(1,top,4.8,1.5).Text=Diagnostics.Names[i];
            rows[i]=Line(5.8,top,20.2,1.5);
            if(i%2==0) rows[i].BackColor=Color.FromArgb(242,247,246);
        }
        Line(1,18,25,1.3).Text="仅在本机检查。复制内容不含截图、物品名或文件路径。";
        var retry=ActionButton("重新检查",1,6);
        retry.Click+=delegate {UpdateReport();};
        copy=ActionButton("复制自检结果",7.4,9);
        copy.Click+=delegate {
            try {Clipboard.SetText(result.CopyText());copy.Text="已复制"; }
            catch(ExternalException) {copy.Text="剪贴板忙，请重试";}
        };
        var close=ActionButton("关闭",21,5);
        close.Click+=delegate {Close();};
        CancelButton=close;
        UpdateReport();
    }
    Label Line(double x,double y,double width,double height) {
        var label=new Label{TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
        label.SetBounds((int)(unit*x),(int)(unit*y),(int)(unit*width),(int)(unit*height));
        Controls.Add(label);
        return label;
    }
    Button ActionButton(string text,double x,double width) {
        var button=new Button{Text=text,UseVisualStyleBackColor=true};
        button.SetBounds((int)(x*unit),(int)(19.65*unit),(int)(width*unit),(int)(1.8*unit));
        Controls.Add(button);
        return button;
    }
    public void UpdateReport() {
        result=inspect();
        headline.Text=result.Headline;
        headline.ForeColor=result.Success?Color.FromArgb(16,113,94):Color.FromArgb(164,83,16);
        advice.Text=result.Advice;
        var values=result.Values();
        for(int i=0;i<rows.Length;i++) rows[i].Text="  "+values[i];
        copy.Text="复制自检结果";
    }
}

#if PORTABLE
// Keep the hint independent of the item layer. Switching game windows may
// hide that layer while the user is still reading the startup message.
sealed class StartupNotice : NativeWindow, IDisposable {
    const string Lead="PetitLabels已启动，请保持游戏以";
    const string Mode="窗口（非全屏）";
    const string End="运行。";
    readonly System.Windows.Forms.Timer expiry=new System.Windows.Forms.Timer{Interval=5000};

    public static void Render(Surface surface,Icon icon,float scale) {
        var size=new Size((int)Math.Ceiling(424*scale),(int)Math.Ceiling(60*scale));
        surface.Ensure(size);
        using(var g=Graphics.FromImage(surface.Image))
        using(var face=new Font("Microsoft YaHei UI",14*scale,FontStyle.Regular,GraphicsUnit.Pixel))
        using(var bold=new Font(face,FontStyle.Bold))
        using(var format=new StringFormat(StringFormat.GenericTypographic))
        using(var paper=new SolidBrush(Color.FromArgb(25,58,54)))
        using(var edge=new Pen(Color.FromArgb(97,139,122),scale))
        using(var ink=new SolidBrush(Color.FromArgb(255,251,231)))
        using(var gold=new SolidBrush(Color.FromArgb(255,216,103)))
        using(var card=Paint.Round(scale,scale,size.Width-2*scale,size.Height-2*scale,15*scale)) {
            g.Clear(Color.Transparent);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.FillPath(paper,card);
            g.DrawPath(edge,card);
            g.DrawIcon(icon,Rectangle.Round(new RectangleF(13*scale,11*scale,38*scale,38*scale)));
            format.LineAlignment=StringAlignment.Center;
            float x=62*scale,y=size.Height/2f;
            g.DrawString(Lead,face,ink,new PointF(x,y),format);
            x+=g.MeasureString(Lead,face,size.Width,format).Width;
            g.DrawString(Mode,bold,gold,new PointF(x,y),format);
            x+=g.MeasureString(Mode,bold,size.Width,format).Width;
            g.DrawString(End,face,ink,new PointF(x,y),format);
        }
    }

    public void Show(Icon icon) {
        try {
            var area=SystemInformation.WorkingArea;
            float scale;
            using(var desktop=Graphics.FromHwnd(IntPtr.Zero))
                scale=Math.Min(desktop.DpiX/96f,area.Width/456f);
            using(var surface=new Surface()) {
                Render(surface,icon??SystemIcons.Application,scale);
                var size=surface.Image.Size;
                int gap=(int)Math.Round(16*scale);
                var pos=new Point(area.Right-size.Width-gap,area.Bottom-size.Height-gap);
                var origin=Point.Empty;
                var blend=new Native.Blend{alpha=255,format=1};
                CreateHandle(Overlay.LayerParams("PetitLabels"));
                if(Native.UpdateLayeredWindow(Handle,IntPtr.Zero,ref pos,ref size,surface.DC,ref origin,0,ref blend,2)
                   && DisplayLayer.Present(Handle,pos,IntPtr.Zero)) {
                    expiry.Tick+=delegate {Dispose();};
                    expiry.Start();
                    return;
                }
            }
        } catch(ExternalException) {
            // A desktop or GDI failure must not stop recognition.
        } catch(ArgumentException) {
            // A missing font style can prevent GDI+ from creating the hint.
        }
        Dispose();
    }
    public void Dispose() {
        expiry.Dispose();
        if(Handle!=IntPtr.Zero) DestroyHandle();
    }
}
#endif

sealed class Overlay : NativeWindow, IDisposable {
    const int FrameReady=0x8000+71;
    const int HostClosed=0x8000+72;
    sealed class Frame {
        public Rectangle Client;
        public Viewport View;
        public Rectangle Box {get {return View.Bounds;}}
        public IntPtr Target;
        public bool Black;
        public string Result;
        public DateTime Time;
#if PORTABLE
        public FlowerStock Flowers;
        public int Generation;
#endif
    }
#if HOSTED
    public const string Title="MaaPetit · 物品名浮窗";
#else
    public const string Title="星布谷地 · 物品名浮窗 0.3.0";
#endif
#if PORTABLE
    StartupNotice startup;
    readonly BreedingPanel breeding;
    readonly ToolStripMenuItem flowerToggle;
    volatile int flowerGeneration; // odd while enabled, fresh session for every opt-in
    bool flowerConflict;
    void StopPanel() {
        breeding.Shortcut(false);
        breeding.Open=false;
        breeding.Hide();
    }
#endif
    readonly NotifyIcon tray;
    readonly ContextMenuStrip menu;
    readonly System.Windows.Forms.Timer timer;
    readonly ToolStripMenuItem pause,only;
    readonly ToolStripItem status,recentStatus,clear;
    readonly bool pauseKey,hoverKey;
    SelfCheck check;
    bool notified,failed,searchFailed,searchConflict;
    volatile string loadingStage="正在启动识别进程";
    string displayedStage;
    volatile Health health;
    volatile Frame recent;
    volatile string missingExtra=null;
    IntPtr readFailed,layerFailed;
    readonly Thread thread;
    readonly IntPtr window;
    readonly Surface surface=new Surface();
    volatile bool stop,paused,editing,clearRequested;
    Finder finder;
    Frame frozen;
    IntPtr game;
    bool registered;
    string query="",lastQuery="";
    bool lastSplit;
    DateTime lastBuild;
    volatile Frame latest;
    volatile string error,ready;
    string last="";
    bool shown;
    DateTime nextLayerCheck;
    Point layerPosition;
    int lastIndex=-1;
    List<Item> painted;
    Rectangle lastBox;
    bool lastStretch,lastTallBag;
    public static CreateParams LayerParams(string caption) {
        return new CreateParams {
            Caption=caption,Style=unchecked((int)0x80000000),
            // WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_TOPMOST
            ExStyle=0x80000 | 0x8000000 | 0x80 | 0x20 | 0x8
        };
    }
    public Overlay(string root) {
        CreateHandle(LayerParams(Title));
        window=Handle;
        pauseKey=Native.RegisterHotKey(Handle,1,0x4003,(int)Keys.N);
        hoverKey=Native.RegisterHotKey(Handle,2,0x4003,(int)Keys.H);
        menu=new ContextMenuStrip();
        status=new ToolStripLabel("正在检查游戏窗口…");
        recentStatus=new ToolStripLabel("正在加载识别组件…");
        menu.Items.Add(status);
        menu.Items.Add(recentStatus);
        menu.Items.Add("浮窗自检与帮助…",null,delegate {ShowCheck();});
        menu.Opening+=delegate {UpdateMenu();};
        pause=new ToolStripMenuItem("暂停显示"+(pauseKey?"     Ctrl+Alt+N":""));
        only=new ToolStripMenuItem("只看指向的物品"+(hoverKey?"     Ctrl+Alt+H":""));
        pause.Click+=delegate {Toggle(1);};
        only.Click+=delegate {Toggle(2);};
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(pause);
        menu.Items.Add(only);
        menu.Items.Add("岛建查找      Ctrl+F").Enabled=false;
#if PORTABLE
        breeding=new BreedingPanel(window);
        flowerToggle=new ToolStripMenuItem("花卉杂交助手     Ctrl+D"){CheckOnClick=true};
        flowerToggle.CheckedChanged+=delegate {
            flowerGeneration++;
            flowerConflict=false;
            StopPanel();
        };
        menu.Items.Add(flowerToggle);
#endif
        clear=menu.Items.Add("清空图鉴记忆…",null,delegate {ClearCollection();});
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出物品名",null,delegate {Application.ExitThread();});
        tray=new NotifyIcon{Text=Title+"（正在启动）",Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath),ContextMenuStrip=menu,Visible=true};
        tray.DoubleClick+=delegate {if(failed) ShowCheck();else Toggle(1);};
        timer=new System.Windows.Forms.Timer{Interval=24};
        timer.Tick+=delegate {Refresh();};
        timer.Start();
        thread=new Thread(delegate(){Loop(root);}) {IsBackground=true,Name="Read inventory"};
        thread.Start();
#if HOSTED
        // The MaaPetit task owns the write end. EOF or a stop request closes
        // this UI even when the agent exits unexpectedly.
        new Thread(delegate() {
            try {Console.OpenStandardInput().ReadByte();}
            catch(IOException) {}
            finally {Native.PostMessage(window,HostClosed,IntPtr.Zero,IntPtr.Zero);}
        }) {IsBackground=true,Name="Task lifetime"}.Start();
#endif
    }
    void UpdateMenu() {
        var d=Inspect();
        status.Text=d.WindowText;
        recentStatus.Text=d.MenuText;
    }
    void UpdateProgress() {
        if(menu.Visible) UpdateMenu();
        if(check!=null && !check.IsDisposed && check.Visible) check.UpdateReport();
    }
    Diagnostics Inspect() {
        var d=new Diagnostics {
            Error=error,Icons=ready,State=health,MissingExtra=missingExtra,
            Loading=loadingStage,
            Paused=paused,Hover=only.Checked
        };
        var h=d.Locate();
        var f=recent;
        if(h!=IntPtr.Zero) {
            d.ReadFailed=Interlocked.CompareExchange(ref readFailed,IntPtr.Zero,IntPtr.Zero)==h;
            d.LayerFailed=layerFailed==h;
            if(f!=null && f.Target==h) {
                d.Seen=f.Time;d.Mode=f.Result[0];d.Black=f.Black;
                foreach(char c in f.Result) if(c=='|') d.Labels++;
            }
        }
        var conflicts=new List<string>();
        if(!pauseKey) conflicts.Add("Ctrl+Alt+N");
        if(!hoverKey) conflicts.Add("Ctrl+Alt+H");
        if(searchConflict) conflicts.Add("Ctrl+F");
#if PORTABLE
        if(flowerConflict) conflicts.Add("Ctrl+D");
#endif
        d.Keys=string.Join(" / ",conflicts);
        d.Evaluate();
        return d;
    }
    void ShowCheck() {
        if(check==null || check.IsDisposed) {
            check=new SelfCheck(Inspect){Icon=tray.Icon};
            check.Show();
        } else {
            check.UpdateReport();
            check.WindowState=FormWindowState.Normal;
            check.Activate();
        }
    }
    void Loop(string root) {
        try {
#if PORTABLE
            string missing=Diagnostics.MissingFile(root,"recognizer.py","collection_view.py",
                @"python\python.exe",@"python\python312.dll",@"python\python312.zip",
                @"resource\data\cuisine_ingredient_icons.npz",@"resource\data\cuisine_dish_icons.npz",
                @"resource\data\flower_inventory.npz",@"resource\data\flower_ui.npz","living-icons-80642a1c.npz");
            if(missing!=null) {error="缺少组件  "+missing;return;}
            missingExtra=Diagnostics.MissingFile(root,"plants.npz","seeds.npz",
                @"resource\model\ocr\rec.onnx",@"resource\model\ocr\keys.txt",@"maafw\onnxruntime_maa.dll");
#endif
            using(var clock=new FrameClock())
            using(var reader=new Reader(root,false,surface,delegate {loadingStage="正在加载识别组件";})) {
                health=reader.State;
                ready=reader.Count;
                string previous="-";
                int still=0;
#if PORTABLE
                int generation=0;
#endif
                while(!stop) {
#if PORTABLE
                    int requested=flowerGeneration;
                    if(requested!=generation) {
                        reader.SetFlowerScan((requested&1)!=0);
                        generation=requested;
                    }
#endif
                    if(clearRequested) {
                        clearRequested=false;
                        reader.ClearCollection();
                        health=reader.State;
                        recent=null;
                        latest=null;
                    }
                    if(editing) {Thread.Sleep(30);continue;}
                    IntPtr target=IntPtr.Zero;
                    Rectangle box=paused?Rectangle.Empty:Native.Game(out target);
                    if(box.IsEmpty) {
                        if(reader.Exited) throw new IOException();
                        latest=null;reader.Reset();previous="-";still=0;Thread.Sleep(100);continue;
                    }
                    var tick=Stopwatch.StartNew();
                    string line;
                    try {line=reader.Read(box,null);}
                    catch(System.ComponentModel.Win32Exception) {
                        Interlocked.Exchange(ref readFailed,target);
                        latest=null;reader.Reset();Thread.Sleep(150);continue;
                    }
                    health=reader.State;
                    IntPtr active;
                    bool valid=!paused && box==Native.Game(out active) && target==active;
                    if(valid) {
                        Interlocked.Exchange(ref readFailed,IntPtr.Zero);
                        var frame=new Frame{Client=box,View=reader.View,Target=target,Black=reader.State.Black,Result=line,Time=DateTime.UtcNow};
#if PORTABLE
                        frame.Generation=generation;
                        frame.Flowers=reader.Flowers;
#endif
                        recent=latest=frame;
                    } else {latest=null;reader.Reset();}
                    still=valid&&line==previous?Math.Min(8,still+1):0;
                    if(still==0) Native.PostMessage(window,FrameReady,IntPtr.Zero,IntPtr.Zero);
                    previous=line;
                    // The interval includes capture and matching. Never queue
                    // earlier frames while a new grid is being recognized.
                    int cadence=(line=="-" || line[0]=='G')?(still==0?15:95):
                                line[0]=='N'?(still>=6?65:18):still>=6?25:10;
                    clock.Delay(cadence-tick.Elapsed.TotalMilliseconds);
                }
            }
        } catch(TimeoutException) {error="识别组件响应超时";}
        catch(InvalidDataException) {error="识别组件版本不匹配";}
        catch(Exception) {error=ready==null?"识别组件启动失败":"识别组件已停止";}
    }
    void RegisterSearch(bool enabled) {
        if(!enabled) {
            if(registered) Native.UnregisterHotKey(Handle,3);
            registered=searchFailed=false;
        } else if(!registered && !searchFailed) {
            registered=Native.RegisterHotKey(Handle,3,0x4002,(int)Keys.F);
            searchFailed=searchConflict=!registered;
        }
    }
    void BeginSearch() {
        Frame f=latest;
        if(paused || finder!=null || f==null || f.Client!=Native.Game() ||
           (f.Result[0]!='S' && f.Result[0]!='E')) return;
        RegisterSearch(false);
        editing=true;
        frozen=f;
        game=Native.GetForegroundWindow();
        finder=new Finder(f.Box,query);
        finder.Changed+=delegate(string value) {query=value;Refresh();};
        finder.Finished+=delegate(bool clear) {EndSearch(clear,true);};
        finder.UpdateCount(f.Result,query);
        finder.Show();
        finder.Activate();
        Native.SetForegroundWindow(finder.Handle);
    }
    void EndSearch(bool clear,bool focus) {
        if(clear) query="";
        Finder open=finder;
        finder=null;
        if(open==null) return;
        if(focus) Native.SetForegroundWindow(game);
        open.Dispose();
        editing=false;
        frozen=null;
        latest=null;
        Hide();
    }
    void ClearCollection() {
        if(MessageBox.Show("清空此 Windows 账户下两个版本共用的物品数量记录？\n之后会重新记忆看到的物品。",
            Title,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
            clearRequested=true;
    }
    void Toggle(int id) {
        if(error!=null) return;
#if PORTABLE
        if(id==4) {
            var f=latest;
            IntPtr target;
            if(!breeding.Registered || !flowerToggle.Checked || paused || editing || f==null ||
               (f.Result[0]!='S' && f.Result[0]!='E') || f.Client!=Native.Game(out target) || target!=f.Target ||
               (DateTime.UtcNow-f.Time).TotalMilliseconds>300) return;
            breeding.Open=!breeding.Open;
            Refresh();
            return;
        }
#endif
        if(id==3) {BeginSearch();return;}
        if(id==1) {EndSearch(true,false);RegisterSearch(false);}
        if(id==1) {
#if PORTABLE
            StopPanel();
#endif
            paused=!paused;
            pause.Checked=paused;
            pause.Text=pause.Text.Replace(paused?"暂停显示":"恢复显示",paused?"恢复显示":"暂停显示");
            latest=null;
            tray.Text=Title+(paused?"（已暂停）":"");
        } else if(id==2) only.Checked=!only.Checked;
        Hide();
    }
    protected override void WndProc(ref Message m) {
        if(m.Msg==FrameReady) {if(!stop) Refresh();return;}
        if(m.Msg==HostClosed) {Application.ExitThread();return;}
        if(m.Msg==0x312) {Toggle(m.WParam.ToInt32());return;}
        if(m.Msg==0x84) {m.Result=new IntPtr(-1);return;}
        if(m.Msg==0x21) {m.Result=new IntPtr(3);return;}
        if(m.Msg==0x10) {Application.ExitThread();return;}
        base.WndProc(ref m);
    }
    void Hide() {
        if(shown) DisplayLayer.Hide(Handle);
        shown=false;
        last="";
        painted=null;
    }
    void CheckLayer(bool force,bool typing) {
        DateTime now=DateTime.UtcNow;
        if(!force && now<nextLayerCheck) return;
        nextLayerCheck=now.AddMilliseconds(250);
        IntPtr target=typing?IntPtr.Zero:Native.GetForegroundWindow();
        if(!typing && Native.Game().IsEmpty) {Hide();return;}
        bool visible=(!force && DisplayLayer.InFront(Handle,target)) ||
                     DisplayLayer.Present(Handle,layerPosition,target);
        layerFailed=visible?IntPtr.Zero:(typing?game:target);
    }
    void Refresh() {
        if(error!=null) {
            if(failed) return;
            failed=true;
            timer.Stop();Hide();
#if PORTABLE
            StopPanel();
            flowerToggle.Enabled=false;
#endif
#if HOSTED
            MessageBox.Show(error,Title,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            Application.ExitThread();
#else
            EndSearch(true,false);RegisterSearch(false);
            Native.UnregisterHotKey(Handle,1);Native.UnregisterHotKey(Handle,2);
            pause.Enabled=only.Enabled=clear.Enabled=false;
            tray.Text=Title+"（启动异常，请右键自检）";
            UpdateProgress();
#endif
            return;
        }
        if(ready==null) {
            string stage=loadingStage;
            if(stage!=displayedStage) {
                displayedStage=stage;
                tray.Text=Title+" · "+stage;
                UpdateProgress();
            }
            return;
        }
        if(!notified) {
            notified=true;
            tray.Text=Title+(paused?"（已暂停）":"");
            UpdateProgress();
#if PORTABLE
            startup=new StartupNotice();
            startup.Show(tray.Icon);
#endif
        }
        bool typing=finder!=null;
        if(typing && (!finder.IsHandleCreated || Native.GetForegroundWindow()!=finder.Handle)) {
            EndSearch(Native.GetForegroundWindow()!=game,false);
            return;
        }
        Frame f=typing?frozen:latest;
        bool valid=!paused && f!=null && (typing ||
            ((DateTime.UtcNow-f.Time).TotalMilliseconds<=300 && f.Client==Native.Game()));
        bool building=valid && (f.Result[0]=='S'||f.Result[0]=='E');
        RegisterSearch(!typing && building);
        bool splitSearch=false;
#if PORTABLE
        bool canPair=!typing && building && flowerToggle.Checked && f.Generation==flowerGeneration;
        breeding.Shortcut(canPair);
        if(canPair) {
            flowerConflict=breeding.Conflict;
            breeding.Update(f.Box,f.Result[0],f.Flowers,f.Target);
            splitSearch=breeding.Open && f.Result[0]=='E' && query!="";
        } else breeding.Hide();
#endif
        if(building) lastBuild=DateTime.UtcNow;
        else if((DateTime.UtcNow-lastBuild).TotalMilliseconds>550 || (valid && f.Result[0]!='-')) query="";
        if(!valid || (f.Result.Length<=1 && !(building && query!=""))) {Hide();return;}
        if(typing) finder.UpdateCount(f.Result,query);
        var items=Item.Parse(f.Result);
        var cursor=Cursor.Position;
        double scale=f.Box.Height/720.0;
        int hover=-1;
        int radius=f.Result[0]=='B'?31:41;
        for(int i=0;i<items.Count;i++) {
            if(f.View.Hit(cursor,items[i],radius)) {hover=i;break;}
        }
        bool shop=f.Result[0]=='G'||f.Result[0]=='N';
        if(shop) hover=-1;
        bool single=only.Checked && !shop && !(building && query!="");
        if(single&&hover<0) {Hide();return;}
        if(f.Result==last&&f.Box==lastBox&&f.View.Stretch==lastStretch&&f.View.TallBag==lastTallBag&&lastIndex==hover&&lastQuery==query&&lastSplit==splitSearch) {
            CheckLayer(false,typing);
            return;
        }
        var region=Paint.Region(f.View,f.Result[0],building && query!="");
        Point delta;
        if(shown && building && !single && last.Length>0 && last[0]==f.Result[0] &&
            query=="" && lastQuery=="" && lastBox==f.Box && lastStretch==f.View.Stretch && lastIndex==hover &&
            Item.Translation(painted,items,f.Result[0],out delta)) {
            Point target=new Point(region.Left+(int)Math.Round(delta.X*f.View.ScaleX),
                                   region.Top+(int)Math.Round(delta.Y*scale));
            // SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE
            if(target==layerPosition || Native.SetWindowPos(Handle,IntPtr.Zero,target.X,target.Y,0,0,0x15)) {
                layerPosition=target;
                last=f.Result;
                CheckLayer(false,typing);
                return;
            }
        }
        painted=items;
        lastQuery=query;lastSplit=splitSearch;
        var origin=Point.Empty;var pos=region.Location;var sz=region.Size;
        var blend=new Native.Blend{alpha=255,format=1};
        lock(surface) {
            // Always clear and repaint under this lock before publishing.
            Paint.Render(surface,f.View,region,f.Result,hover,single,query,splitSearch);
            if(!Native.UpdateLayeredWindow(Handle,IntPtr.Zero,ref pos,ref sz,surface.DC,ref origin,0,ref blend,2)) {
                layerFailed=f.Target;Hide();return;
            }
            Native.GdiFlush();
        }
        bool restore=!shown || f.Box!=lastBox;
        shown=true;last=f.Result;lastBox=f.Box;lastStretch=f.View.Stretch;lastTallBag=f.View.TallBag;lastIndex=hover;layerPosition=pos;
        CheckLayer(restore,typing);
    }
    public void Dispose() {
        timer.Stop();stop=true;
#if PORTABLE
        breeding.Dispose();
        if(startup!=null) startup.Dispose();
#endif
        if(check!=null) check.Dispose();
        EndSearch(true,false);RegisterSearch(false);
        Hide();
        Native.UnregisterHotKey(Handle,1);Native.UnregisterHotKey(Handle,2);
        tray.Visible=false;
        var icon=tray.Icon;
        tray.Dispose();menu.Dispose();timer.Dispose();
        if(icon!=null) icon.Dispose();
        thread.Join(1900);
        lock(surface) surface.Dispose();
        DestroyHandle();
    }
}

static class Program {
    public static string Here=AppDomain.CurrentDomain.BaseDirectory;
    static string FindHome() {
#if HOSTED
        var dirs=new List<string>{Path.GetFullPath(Path.Combine(Here,".."))};
#elif PORTABLE
        return Here; // Portable preflight runs after the tray icon is available.
#else
        var dirs=new List<string>{Here,Path.GetFullPath(Path.Combine(Here,".."))};
        var file=Path.Combine(Here,"maapetit.path");
        if(File.Exists(file)) dirs.Add(File.ReadAllText(file,Encoding.UTF8).Trim().Trim('"'));
#endif
#if !PORTABLE
        foreach(var p in dirs)
            if(File.Exists(Path.Combine(p,"python","python.exe")) &&
               File.Exists(Path.Combine(p,"resource","data","cuisine_ingredient_icons.npz"))) return p;
        throw new Exception("找不到 MaaPetit 运行环境。请将程序目录中的 maapetit.path 内容改为 MaaPetit.exe 所在文件夹的完整路径。");
#endif
    }
    // Offline test uses the same region selection, Python pipe and text renderer.
    static void Preview(string home,string[] args) {
        using(var scratch=new Surface())
        using(var reader=new Reader(home,true,scratch))
        using(var sample=new Bitmap(args[1])) {
            var box=new Rectangle(0,0,sample.Width,sample.Height);
            var result=reader.Read(box,sample);
            if(result.Length<=1) {File.WriteAllText(args[2]+".txt",result);throw new Exception("未识别到可显示的物品");}
            var region=Paint.Region(reader.View,result[0],args.Length==4);
            using(var surface=new Surface())
            using(var preview=sample.Clone(region,PixelFormat.Format32bppArgb)) {
                Paint.Render(surface,reader.View,region,result,-1,false,args.Length==4?args[3]:"");
                var labels=surface.Image;
                using(var g=Graphics.FromImage(preview)) g.DrawImageUnscaled(labels,0,0);
                // Clip to inventory only. Do not export bottom-of-screen account text.
                int bottom=reader.View.Bounds.Top+(int)((reader.View.Height-20)*reader.View.ScaleY);
                var area=new Rectangle(0,0,preview.Width,Math.Min(preview.Height,bottom-region.Top));
                using(var cropped=preview.Clone(area,PixelFormat.Format32bppArgb))
                    cropped.Save(args[2],ImageFormat.Png);
                using(var g=Graphics.FromImage(sample)) g.DrawImageUnscaled(labels,region.Location);
                string next=reader.Read(box,sample);
                File.WriteAllLines(args[2]+".txt",new[]{result,next},Encoding.UTF8);
                if(Environment.GetEnvironmentVariable("LABELS_VERIFY")=="1" && result[0]!='G') {
                    Thread.Sleep(145);
                    reader.Read(box,sample);
                    Thread.Sleep(145);
                    reader.Read(box,sample);
                    File.WriteAllText(args[2]+".json",reader.PreviewCounts(),new UTF8Encoding(false));
                }
            }
        }
    }
    [STAThread] public static int Main(string[] args) {
        try {
            try {Native.SetProcessDpiAwarenessContext(new IntPtr(-4));} catch(EntryPointNotFoundException) {Native.SetProcessDPIAware();}
            Application.EnableVisualStyles();
            string home=FindHome();
            if((args.Length==3||args.Length==4)&&args[0]=="--preview") {Preview(home,args);return 0;}
#if HOSTED
            if(args.Length!=1||args[0]!="--maa") throw new Exception("请从 MaaPetit 的实验性任务中启动物品名浮窗。");
#endif
            bool first;
            using(var instance=new Mutex(true,@"Local\MaaPetit-ItemLabels-1",out first)) {
                if(!first) {
#if HOSTED
                    return 3;
#else
                    MessageBox.Show("物品名浮窗已在运行。点任务栏右下角的 ∧，右键浮窗图标，选择“浮窗自检与帮助”。若使用旧版，请先退出旧版。",Overlay.Title);return 0;
#endif
                }
                using(var app=new Overlay(home)) Application.Run();
            }
            return 0;
        } catch(Exception ex) {
            if(args.Length>0) Console.Error.WriteLine(ex.ToString());
#if PORTABLE
            else MessageBox.Show("浮窗启动失败。"+Diagnostics.Repair,Overlay.Title,MessageBoxButtons.OK,MessageBoxIcon.Error);
#else
            else MessageBox.Show(ex.Message,Overlay.Title,MessageBoxButtons.OK,MessageBoxIcon.Error);
#endif
            return 1;
        }
    }
}
