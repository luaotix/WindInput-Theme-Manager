using System;
using System.IO;
using Wic=System.Windows.Media.Imaging;
using Media=System.Windows.Media;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// 汇合隔离桌面中清风候选窗的原始 BGRA 图层，输出带透明度的 PNG。
static class SceneEncoder {
    static int Dim(int v) {
        if (v <= 0 || v > 8192) throw new InvalidDataException();
        return v;
    }

    static void Paint(BinaryReader input, Graphics g) {
        int x=input.ReadInt32(), y=input.ReadInt32(), w=Dim(input.ReadInt32()), h=Dim(input.ReadInt32());
        int n=checked(w*h*4);
        var data=input.ReadBytes(n);
        if (data.Length!=n) throw new EndOfStreamException();
        bool transparent=true;
        for(int i=3;i<n;i+=4) if(data[i]!=0) { transparent=false;break; }
        if (transparent) {
            if (!Array.Exists(data, value => value != 0)) return;
            for(int i=3;i<n;i+=4) data[i]=255;
        }
        var buffer=GCHandle.Alloc(data,GCHandleType.Pinned);
        try {
            using (var part=new Bitmap(w,h,w*4,PixelFormat.Format32bppPArgb,buffer.AddrOfPinnedObject()))
                g.DrawImageUnscaled(part,x,y);
        } finally {buffer.Free();}
    }

    // The black pass already contains premultiplied colour. White minus black
    // gives the transmitted background. Reject clipped or unstable pairs.
    static bool Matte(BinaryReader input, Graphics g, int w, int h, out Rectangle crop) {
        int n=checked(w*h*4);
        var black=input.ReadBytes(n);
        var white=input.ReadBytes(n);
        if(black.Length!=n || white.Length!=n) throw new EndOfStreamException();
        int l=w,t=h,r=-1,b=-1,unstable=0,solid=0;
        for(int y=0,i=0;y<h;y++) for(int x=0;x<w;x++,i+=4) {
            int db=white[i]-black[i], dg=white[i+1]-black[i+1], dr=white[i+2]-black[i+2];
            int min=Math.Min(db,Math.Min(dg,dr)), max=Math.Max(db,Math.Max(dg,dr));
            if(min < -5 || max-min>12) unstable++;
            int a=Math.Min(255,255-(db+dg+dr-min-max));
            a=Math.Max(a,Math.Max(black[i],Math.Max(black[i+1],black[i+2])));
            black[i+3]=(byte)a;
            if(a==0)continue;
            if(a>180)solid++;
            l=Math.Min(l,x);t=Math.Min(t,y);r=Math.Max(r,x);b=Math.Max(b,y);
        }
        crop=Rectangle.Empty;
        if(solid<32 || unstable>solid/25 || l<1 || t<1 || r>=w-1 || b>=h-1)return false;
        crop=Rectangle.FromLTRB(l-1,t-1,r+2,b+2);
        var buffer=GCHandle.Alloc(black,GCHandleType.Pinned);
        try {
            using(var part=new Bitmap(w,h,w*4,PixelFormat.Format32bppPArgb,buffer.AddrOfPinnedObject()))
                g.DrawImageUnscaled(part,0,0);
        } finally {buffer.Free();}
        return true;
    }

    // Turn an isolated copy of the original artwork into a coverage mask.
    // Keep the source pixel grid for nine-slice borders and repeat patterns.
    static byte[] WhiteArtwork(byte[] data) {
        using(var stream=new MemoryStream(data)) {
            var frame=Wic.BitmapFrame.Create(stream,Wic.BitmapCreateOptions.IgnoreColorProfile,Wic.BitmapCacheOption.OnDemand);
            int w=Dim(frame.PixelWidth),h=Dim(frame.PixelHeight);
            if(w*h>4000000) throw new InvalidDataException();
            var src=new Wic.FormatConvertedBitmap(frame,Media.PixelFormats.Bgra32,null,0);
            byte[] pixels=new byte[w*h*4];
            src.CopyPixels(pixels,w*4,0);
            for(int i=0;i<pixels.Length;i+=4)pixels[i]=pixels[i+1]=pixels[i+2]=255;
            var png=new Wic.PngBitmapEncoder();
            png.Frames.Add(Wic.BitmapFrame.Create(Wic.BitmapSource.Create(w,h,96,96,Media.PixelFormats.Bgra32,null,pixels,w*4)));
            using(var result=new MemoryStream()) {
                png.Save(result);
                return result.ToArray();
            }
        }
    }

    // White on black gives alpha even where PrintWindow flattened a shadow.
    static bool ApplyMask(byte[] color,byte[] mask) {
        int visible=0,invalid=0;
        for(int i=0;i<color.Length;i+=4) {
            int a=Math.Max(mask[i],Math.Max(mask[i+1],mask[i+2]));
            int peak=Math.Max(color[i],Math.Max(color[i+1],color[i+2]));
            if(peak>a+8)invalid++;
            if(a>0)visible++;
            color[i+3]=(byte)Math.Max(a,peak);
        }
        return visible>=16 && invalid<=visible/50;
    }

    static Rectangle Ink(byte[] mask,int width) {
        int l=width,t=mask.Length,r=-1,b=-1;
        for(int i=0;i<mask.Length;i+=4) {
            if(mask[i]<4 && mask[i+1]<4 && mask[i+2]<4)continue;
            int x=(i/4)%width,y=(i/4)/width;
            l=Math.Min(l,x); t=Math.Min(t,y); r=Math.Max(r,x); b=Math.Max(b,y);
        }
        return r<l ? Rectangle.Empty : Rectangle.FromLTRB(l,t,r+1,b+1);
    }

    static void DrawLayer(Graphics g,byte[] pixels,int w,int h,Rectangle source,Rectangle dest) {
        var buffer=GCHandle.Alloc(pixels,GCHandleType.Pinned);
        try {
            using(var part=new Bitmap(w,h,w*4,PixelFormat.Format32bppPArgb,buffer.AddrOfPinnedObject()))
            using(var attr=new ImageAttributes()) {
                attr.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY);
                g.DrawImage(part,dest,source.X,source.Y,source.Width,source.Height,GraphicsUnit.Pixel,attr);
            }
        } finally {buffer.Free();}
    }

    static byte[] ReadLayer(BinaryReader input,int w,int h) {
        int n=checked(w*h*4);
        if(n>48000000)throw new InvalidDataException();
        var pixels=input.ReadBytes(n);
        if(pixels.Length!=n)throw new EndOfStreamException();
        return pixels;
    }

    // Measure the original glyphs before increasing the font. Status and toast
    // have fixed insets. Enlarging the entire control would change the design.
    static bool Composite(BinaryReader input,Graphics g,int w,int h,bool text) {
        var bg=ReadLayer(input,w,h);
        var alpha=ReadLayer(input,w,h);
        var bounds=new Rectangle(0,0,w,h);
        if(!text) {
            if(!ApplyMask(bg,alpha))return false;
            DrawLayer(g,bg,w,h,bounds,bounds);
            return true;
        }
        var target=Ink(ReadLayer(input,w,h),w);
        int tw=Dim(input.ReadInt32()),th=Dim(input.ReadInt32());
        var glyphs=ReadLayer(input,tw,th);
        var coverage=ReadLayer(input,tw,th);
        var src=Ink(coverage,tw);
        if(!ApplyMask(bg,alpha) || !ApplyMask(glyphs,coverage) || src.IsEmpty || target.IsEmpty ||
           target.Width>=w || target.Height>=h || src.Width>=tw || src.Height>=th)return false;
        g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.Half;
        DrawLayer(g,bg,w,h,bounds,new Rectangle(0,0,2*w,2*h));
        DrawLayer(g,glyphs,tw,th,src,new Rectangle(2*target.X,2*target.Y,2*target.Width,2*target.Height));
        return true;
    }

    static void Main() {
        using(var input=new BinaryReader(Console.OpenStandardInput()))
        using(var output=new BinaryWriter(Console.OpenStandardOutput())) {
            for(;;) {
                int count;
                try {count=input.ReadInt32();} catch(EndOfStreamException) {return;}
                if(count==-3) {
                    int length=input.ReadInt32();
                    if(length<1 || length>32*1024*1024)throw new InvalidDataException();
                    var data=input.ReadBytes(length);
                    byte[] png;
                    try {png=WhiteArtwork(data);}
                    catch(Exception) {png=new byte[0];}
                    output.Write(png.Length);output.Write(png);output.Flush();
                    continue;
                }
                if(count<-4 || count==0 || count>64)throw new InvalidDataException();
                int width=Dim(input.ReadInt32()),height=Dim(input.ReadInt32());
                int scale=count==-4 ? 2 : 1;
                using(var bmp=new Bitmap(Dim(width*scale),Dim(height*scale),PixelFormat.Format32bppPArgb))
                using(var stream=new MemoryStream()){
                    Rectangle crop=Rectangle.Empty;
                    using(var g=Graphics.FromImage(bmp)) {
                        if(count<0) {
                            bool ok=count==-1 ? Matte(input,g,width,height,out crop) : Composite(input,g,width,height,count==-4);
                            output.Write(ok);
                            if(!ok) {output.Flush();continue;}
                        } else for(int i=0;i<count;i++)Paint(input,g);
                    }
                    if(count==-1) {
                        using(var part=bmp.Clone(crop,bmp.PixelFormat))part.Save(stream,ImageFormat.Png);
                    } else bmp.Save(stream,ImageFormat.Png);
                    output.Write((int)stream.Length);
                    output.Write(stream.GetBuffer(),0,(int)stream.Length);
                    output.Flush();
                }
            }
        }
    }
}
