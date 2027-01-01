using Avalonia.Controls;
using Avalonia.Threading;
using LanCamDesk.Desktop.Services;
using LanCamDesk.Desktop.Views;

namespace LanCamDesk.Desktop.Tests;

public class VlcVideoViewTests
{
    private static int _avaloniaInitialized;

    private static void EnsureAvaloniaInitialized()
    {
        if (Interlocked.Exchange(ref _avaloniaInitialized, 1) == 0)
        {
            Program.BuildAvaloniaApp().SetupWithoutStarting();
        }
    }

    [Fact]
    public void AttachesWin32HwndWhenShownAfterMediaPlayerBound()
    {
        Exception? failure = null;
        var done = new ManualResetEventSlim(false);

        var staThread = new Thread(() =>
        {
            try
            {
                EnsureAvaloniaInitialized();
                using var streamPlayer = new LibVlcStreamPlayer();
                Assert.True(streamPlayer.IsAvailable, streamPlayer.InitializationError);
                var mediaPlayer = streamPlayer.MediaPlayer!;
                Assert.Equal(IntPtr.Zero, mediaPlayer.Hwnd);

                // Reproduce exact MainWindow MVVM lifecycle:
                // 1. MediaPlayer is bound while VlcVideoView.IsVisible == false.
                var videoView = new VlcVideoView
                {
                    MediaPlayer = mediaPlayer,
                    IsVisible = false,
                    Width = 320,
                    Height = 180,
                };
                var window = new Window
                {
                    Width = 400,
                    Height = 300,
                    ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Position = new Avalonia.PixelPoint(-2000, -2000),
                    Content = videoView,
                };

                window.Show();
                Dispatcher.UIThread.RunJobs();

                // 2. Flip IsVisible = true (simulating Play / Save & Connect).
                videoView.IsVisible = true;
                var deadline = DateTime.UtcNow.AddSeconds(3);
                while (mediaPlayer.Hwnd == IntPtr.Zero && DateTime.UtcNow < deadline)
                {
                    Dispatcher.UIThread.RunJobs();
                    Thread.Sleep(20);
                }

                var firstHwnd = mediaPlayer.Hwnd;
                Assert.NotEqual(IntPtr.Zero, firstHwnd);

                // 3. Simulate Stop (IsVisible = false) followed by Play again (IsVisible = true).
                videoView.IsVisible = false;
                Dispatcher.UIThread.RunJobs();
                videoView.IsVisible = true;
                deadline = DateTime.UtcNow.AddSeconds(3);
                while (mediaPlayer.Hwnd == IntPtr.Zero && DateTime.UtcNow < deadline)
                {
                    Dispatcher.UIThread.RunJobs();
                    Thread.Sleep(20);
                }

                Assert.NotEqual(IntPtr.Zero, mediaPlayer.Hwnd);

                // 4. Clean teardown mirrors ShutdownAsync.
                videoView.IsVisible = false;
                videoView.MediaPlayer = null;
                Dispatcher.UIThread.RunJobs();
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                done.Set();
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.IsBackground = true;
        staThread.Start();

        Assert.True(done.Wait(TimeSpan.FromSeconds(20)), "STA VideoView test timed out.");
        if (failure is not null) throw new InvalidOperationException("STA VideoView test failed.", failure);
    }
}
