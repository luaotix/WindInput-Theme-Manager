using System;
using System.IO;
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

    static void Main() {
        using(var input=new BinaryReader(Console.OpenStandardInput()))
        using(var output=new BinaryWriter(Console.OpenStandardOutput())) {
            for(;;) {
                int count;
                try {count=input.ReadInt32();} catch(EndOfStreamException) {return;}
                if(count<1||count>64)throw new InvalidDataException();
                int width=Dim(input.ReadInt32()),height=Dim(input.ReadInt32());
                using(var bmp=new Bitmap(width,height,PixelFormat.Format32bppPArgb))
                using(var stream=new MemoryStream()){
                    using(var g=Graphics.FromImage(bmp))
                        for(int i=0;i<count;i++)Paint(input,g);
                    bmp.Save(stream,ImageFormat.Png);
                    output.Write((int)stream.Length);
                    output.Write(stream.GetBuffer(),0,(int)stream.Length);
                    output.Flush();
                }
            }
        }
    }
}
