using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Threading.Tasks;
using System.Windows.Threading;

public partial class VoxWindow {
    static byte[] RemoteIcon(FrameworkElement art){
        var box=new Viewbox{Width=160,Height=160,Child=art};
        box.Measure(new Size(160,160));box.Arrange(new Rect(0,0,160,160));box.UpdateLayout();
        var target=new RenderTargetBitmap(160,160,96,96,PixelFormats.Pbgra32);
        target.Render(box);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(target));
        using var output=new MemoryStream();png.Save(output);return output.ToArray();
    }
    // Only bundled visuals are shared. Personal photos, files and device names stay on the PC.
    async Task<Dictionary<string,byte[]>> RemoteArtwork(){
        var assets=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        for(int i=0;i<names.Length;i++){
            var art=(FrameworkElement)((DataTemplate)FindResource("WheelVoice"+i)).LoadContent();
            assets.Add("/assets/v"+i+".png",RemoteIcon(art));
            if(i%6==5)await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
        }
        for(int i=0;i<Icons.Children.Count;i++){
            var icon=(Button)Icons.Children[i];
            var source=(System.Windows.Shapes.Path)((Canvas)((Viewbox)icon.Content).Child).Children[0];
            var canvas=new Canvas{Width=24,Height=24};
            canvas.Children.Add(new System.Windows.Shapes.Path{Data=source.Data,Stroke=source.Stroke,StrokeThickness=1.9,
                StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round});
            assets.Add("/assets/p"+i+".png",RemoteIcon(canvas));
        }
        foreach(var font in new[]{"Nunito_600SemiBold.ttf","Nunito_800ExtraBold.ttf","Nunito-OFL.txt"}){
            using var stream=Application.GetResourceStream(new Uri("Fonts/"+font,UriKind.Relative)).Stream;
            using var bytes=new MemoryStream();stream.CopyTo(bytes);assets.Add("/assets/"+font,bytes.ToArray());
        }
        return assets;
    }
}
