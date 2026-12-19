using System.IO.Pipes;
using System.IO;
using System.Threading;
using MessageBox = System.Windows.MessageBox;
using System.Windows;
namespace Orfen;
 public partial class App : System.Windows.Application { static string MutexName=>"Orfen.SingleInstance.v1"+OrfenData.InstanceSuffix; static string PipeName=>"Orfen.Activate.v1"+OrfenData.InstanceSuffix; Mutex? mutex; CancellationTokenSource? cancel; bool ownsMutex;
 protected override void OnStartup(StartupEventArgs e){mutex=new Mutex(true,MutexName,out var first);if(!first){ActivateExisting();mutex.Dispose();mutex=null;Shutdown();return;}ownsMutex=true;base.OnStartup(e);WindowPlacementSettings.RegisterAuxiliaryCentering();try{_ = OrfenData.ProfileRoot;}catch(Exception error){MessageBox.Show("Could not migrate the existing profile. The original profile remains unchanged."+Environment.NewLine+error.Message,"Orfen",MessageBoxButton.OK,MessageBoxImage.Error);Shutdown();return;}ShutdownMode=ShutdownMode.OnExplicitShutdown;AppText.Language=AppPreferences.Load().Language;if(!CheckRuntimeTerms()){Shutdown();return;}MainWindow=new MainWindow();MainWindow.Show();ShutdownMode=ShutdownMode.OnMainWindowClose;cancel=new();_ = ListenAsync(cancel.Token);}
 bool CheckRuntimeTerms()=>true;
 async Task ListenAsync(CancellationToken token){while(!token.IsCancellationRequested){try{await using var pipe=new NamedPipeServerStream(PipeName,PipeDirection.In,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);await pipe.WaitForConnectionAsync(token);await Dispatcher.InvokeAsync(()=>((MainWindow)MainWindow!).RestoreFromTray());}catch(OperationCanceledException){break;}catch{await Task.Delay(150,token);}}}
 static void ActivateExisting(){try{using var pipe=new NamedPipeClientStream(".",PipeName,PipeDirection.Out);pipe.Connect(700);}catch{}}
 protected override void OnExit(ExitEventArgs e){cancel?.Cancel();cancel?.Dispose();if(ownsMutex)mutex?.ReleaseMutex();mutex?.Dispose();base.OnExit(e);}}
