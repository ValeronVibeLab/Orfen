using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using Orfen;

internal static class Stage21Render
{
    internal static void Run(string directory)
    {
        if(!OrfenData.IsPortable)throw new InvalidOperationException("Isolated profile required");
        Directory.CreateDirectory(directory);
        var app=new App{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.InitializeComponent();
        void Capture(FrameworkElement element, double width, double height, string name)
        {
            element.Measure(new Size(width,height));
            element.Arrange(new Rect(0,0,width,height));
            element.UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)width,(int)height,96,96,PixelFormats.Pbgra32);
            bitmap.Render(element);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream=File.Create(Path.Combine(directory,name+".png"));encoder.Save(stream);
        }
        var panel=new LaboratoryPanel();
        Capture(panel,540,700,"development");
        var settings=new ModelSettingsWindow("test.gguf",new ModelProfile(),false);
        var content=(FrameworkElement)settings.Content;settings.Content=null;
        Capture(content,900,1000,"model-settings");
        settings.Close();
    }
}
