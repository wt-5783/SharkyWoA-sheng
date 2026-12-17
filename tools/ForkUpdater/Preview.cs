#if PREVIEW
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace ShengForkUpdater;

public sealed partial class MainWindow
{
    internal async void Capture(string dir)
    {
        try {
            Installed.Text = "v1.9.2-hotfix";
            Offer(Release.Initial,true);
            await Save(dir,"ready",ElementTheme.Light);
            await Save(dir,"dark",ElementTheme.Dark);
            Display(Stage.Downloading,"正在下载更新","已下载 46%");
            Progress.IsIndeterminate = false;
            Progress.Value = 46;
            await Save(dir,"progress",ElementTheme.Light);
            Environment.Exit(0);
        } catch(Exception ex) {
            File.WriteAllText(Path.Combine(dir,"error.txt"),ex.ToString());
            Environment.Exit(1);
        }
    }

    async Task Save(string dir,string name,ElementTheme theme)
    {
        Root.RequestedTheme=theme;
        // RenderTargetBitmap omits the compositor's Mica backdrop.
        Root.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(
            theme == ElementTheme.Dark ? Windows.UI.Color.FromArgb(255,32,32,32)
                                       : Windows.UI.Color.FromArgb(255,243,243,243));
        await Task.Delay(1000);
        var bmp = new RenderTargetBitmap();
        await bmp.RenderAsync(Root);
        var pixels = await bmp.GetPixelsAsync();
        using var reader = DataReader.FromBuffer(pixels);
        var data = new byte[pixels.Length];
        reader.ReadBytes(data);
        using var output = new InMemoryRandomAccessStream();
        var png=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,output);
        png.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,(uint)bmp.PixelWidth,(uint)bmp.PixelHeight,96,96,data);
        await png.FlushAsync();
        using var src=new DataReader(output.GetInputStreamAt(0));
        await src.LoadAsync((uint)output.Size);
        var result=new byte[output.Size];
        src.ReadBytes(result);
        File.WriteAllBytes(Path.Combine(dir,name+".png"),result);
    }
}
#endif
