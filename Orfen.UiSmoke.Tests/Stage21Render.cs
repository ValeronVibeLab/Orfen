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
        var settings=new ControlPanelWindow(true,false,true,false,
            new ModelPanelInfo("test","GGUF","unknown","unknown","unknown","offline","test.gguf","llama","n/a","unknown","unknown","unknown","unknown","unknown"),
            new AgentModuleSettings(),true,new ResponseProcessingPreferences(),new ModelProfile(),ThinkingSupport.Unknown,null,
            new ContextPanelInfo("unknown","unknown","Auto","test",true,"history","",""),new AgentExecutionOptions(),()=>{});
        var content=(FrameworkElement)settings.Content;settings.Content=null;
        Capture(content,960,720,"model-settings");
        settings.Close();
    }
}
