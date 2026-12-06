using CommunityToolkit.Maui;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.LifecycleEvents;

namespace ASecureNoteMaker
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .UseMauiCommunityToolkit() // Initialize the Community Toolkit
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                    fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                });

#if DEBUG
            builder.Logging.AddDebug();
#endif

#if WINDOWS
            // Ask about unsaved changes when the window's close button (or Alt+F4) is used.
            builder.ConfigureLifecycleEvents(events => events.AddWindows(windows => windows.OnWindowCreated(window =>
            {
                bool closeConfirmed = false;
                window.AppWindow.Closing += async (_, args) =>
                {
                    if (closeConfirmed || MainPage.Current is not { } page)
                        return;

                    args.Cancel = true;
                    if (await page.ConfirmCloseAsync())
                    {
                        closeConfirmed = true;
                        window.Close();
                    }
                };
            })));
#endif

            return builder.Build();
        }
    }
}
