using System;
using System.Threading;
using System.Windows.Threading;

namespace Anemos.UI
{
    /// <summary>
    /// Makes the icons and the picture of the fan in a thread of its own while the window waits in the tray. Without it, the window made them when it opened the
    /// first time, and that was a good part of the wait. Everything it makes is frozen, so the window can use it.
    /// </summary>
    internal static class DrawAhead
    {
        /// <param name="pixels">The size of the picture of the fan on the screen.</param>
        public static void Start(ColorSet colors, double pixels)
        {
            if (FanPicture.IsMade(colors, pixels)) return;
            var thread = new Thread(() =>
            {
                try
                {
                    IconSet.MakeAll();
                    FanPicture.Of(colors, pixels);
                }
                catch (Exception) { }       // the window makes what is missing when it needs it
                finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
            }) { IsBackground = true, Name = "Drawings" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
    }
}
