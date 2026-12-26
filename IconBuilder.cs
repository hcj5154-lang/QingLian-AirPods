using System;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Collections.Generic;

class IconBuilder {
    [STAThread] static void Main() {
        int[] sizes = {16,20,24,32,40,48,64,128,256};
        var all = new List<byte[]>();
        foreach(int px in sizes){
            FrameworkElement v;
            using (var f=File.OpenRead("Logo.xaml")) v=(FrameworkElement)XamlReader.Load(f);
            v.Measure(new Size(px,px));
            v.Arrange(new Rect(0,0,px,px));
            v.UpdateLayout();
            var bmp = new RenderTargetBitmap(px,px,96,96,PixelFormats.Pbgra32);
            bmp.Render(v);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
            using(var ms = new MemoryStream()){ enc.Save(ms); all.Add(ms.ToArray()); }
        }
        using(var b = new BinaryWriter(File.Create("QingLian.ico"))){
            b.Write((short)0); b.Write((short)1); b.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for(int k=0; k<sizes.Length;k++){
                b.Write((byte)sizes[k]); b.Write((byte)sizes[k]); b.Write((short)0);
                b.Write((short)1); b.Write((short)32); b.Write(all[k].Length); b.Write(offset);
                offset += all[k].Length;
            }
            foreach(byte[] bytes in all) b.Write(bytes);
        }
    }
}
