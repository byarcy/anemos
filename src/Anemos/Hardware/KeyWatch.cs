using System;
using Anemos.Config;

namespace Anemos.Hardware
{
    public enum KeyNews { CapsOn, CapsOff, NumOn, NumOff, WindowsKeyLocked, WindowsKeyUnlocked, TouchpadOn, TouchpadOff, LightBrighter, LightDimmer, MicrophoneOn, MicrophoneMuted, FnLockOn, FnLockOff }

    /// <summary>
    /// What the special keys of the laptop did. Windows or the laptop do the work, and Anemos only says it: Acer's programs showed it before.
    /// Without the notices nothing is watched. Create it on the thread of the windows.
    /// </summary>
    internal sealed class KeyWatch : IDisposable
    {
        private readonly LockKeys locks;
        private readonly TouchpadKey touchpad;
        private readonly Microphone microphone;
        private readonly KeyboardUse keyboard;
        private readonly FnLock fnLock;
        private volatile bool notices;
        private PredatorUse predatorKey = PredatorUse.Nothing;

        public KeyWatch(ModeKey modeKey, KeyboardUse keyboard, Action<string> log)
        {
            this.keyboard = keyboard;
            locks = new LockKeys(log);
            touchpad = new TouchpadKey(log);
            microphone = new Microphone(log);
            fnLock = new FnLock(microphone, log);
            fnLock.TouchpadChanged += on => Tell(on ? KeyNews.TouchpadOn : KeyNews.TouchpadOff);
            fnLock.BrightnessChanged += level => { if (notices) BrightnessChanged?.Invoke(level); };
            locks.Changed += (key, on) => Tell(key == LockKeys.Caps ? on ? KeyNews.CapsOn : KeyNews.CapsOff : on ? KeyNews.NumOn : KeyNews.NumOff);
            touchpad.Changed += on => Tell(on ? KeyNews.TouchpadOn : KeyNews.TouchpadOff);
            microphone.Changed += muted => Tell(muted ? KeyNews.MicrophoneMuted : KeyNews.MicrophoneOn);
            modeKey.LightChanged += brighter => Tell(brighter ? KeyNews.LightBrighter : KeyNews.LightDimmer);
            keyboard.NamelessPressed += key =>
            {
                if (key == NamelessKey.Predator) { if (predatorKey != PredatorUse.Nothing) PredatorPressed?.Invoke(predatorKey); }
                else Tell(key == NamelessKey.WindowsKeyLocked ? KeyNews.WindowsKeyLocked : KeyNews.WindowsKeyUnlocked);
            };
        }

        /// <summary>Raised on any thread.</summary>
        public event Action<KeyNews> Happened;

        /// <summary>The Fn lock changed the brightness of the screen, 0 to 100. Raised on another thread.</summary>
        public event Action<int> BrightnessChanged;

        /// <summary>The key with the Predator logo, next to Num Lock, with what it has to do. Raised on the thread of the windows, and never with nothing to do.</summary>
        public event Action<PredatorUse> PredatorPressed;

        /// <summary>Call it on the thread of the windows.</summary>
        public void Choose(PredatorUse predator, bool showNotices)
        {
            predatorKey = predator;
            notices = showNotices;
            keyboard.HearNameless(predator != PredatorUse.Nothing || showNotices);
            locks.Watch(showNotices);
            touchpad.Watch(showNotices);
            microphone.Watch(showNotices);
        }

        public bool FnLocked => fnLock.On;

        /// <summary>Call it on the thread of the windows.</summary>
        /// <param name="tell">The user has just changed it.</param>
        public void LockFn(bool on, bool tell)
        {
            fnLock.Set(on);
            if (tell) Tell(fnLock.On ? KeyNews.FnLockOn : KeyNews.FnLockOff);
        }

        private void Tell(KeyNews news)
        {
            if (notices) Happened?.Invoke(news);
        }

        public void Dispose()
        {
            keyboard.HearNameless(false);
            fnLock.Dispose();
            locks.Dispose();
            touchpad.Dispose();
            microphone.Dispose();
        }
    }
}
