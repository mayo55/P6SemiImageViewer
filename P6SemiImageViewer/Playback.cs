using System;

namespace P6SemiImageViewer
{
    // Time is measured by a monotonic clock. Present every frame, even after a slow paint.
    internal sealed class Playback
    {
        public int Count { get; private set; }
        public int Index { get; private set; }
        public bool Playing { get; private set; }
        public bool Finished { get; private set; }
        public bool Loop;
        public double Fps { get; private set; }
        private double next;

        public Playback(int count, int start, double fps)
        {
            if (count < 1 || start < 0 || start >= count) throw new ArgumentOutOfRangeException();
            Count = count;
            Index = start;
            SetSpeed(fps, 0);
        }

        public void SetSpeed(double fps, double now)
        {
            if (!(fps >= 1 && fps <= 60)) throw new ArgumentOutOfRangeException("fps");
            Fps = fps;
            next = now + 1 / Fps;
        }

        public void Pause() { Playing = false; }

        public void Play(double now, bool rewind)
        {
            if (Count < 2) return;
            if (rewind && Index == Count - 1) Index = 0;
            Finished = false;
            Playing = true;
            next = now + 1 / Fps;
        }

        public void Seek(int index)
        {
            Pause();
            Finished = false;
            Index = Math.Min(Count - 1, Math.Max(0, index));
        }

        // True means the playhead or the play/pause state changed.
        public bool Tick(double now)
        {
            if (!Playing || now < next) return false;
            if (Index < Count - 1) Index++;
            else if (Loop) Index = 0;
            else { Pause(); Finished = true; }
            next += 1 / Fps;
            if (next <= now) next = now + 1 / Fps;
            return true;
        }

        public static string Time(int frames, double fps)
        {
            long tenths = (long)Math.Round(10.0 * frames / fps);
            return String.Format("{0:00}:{1:00}.{2}", tenths / 600, tenths / 10 % 60, tenths % 10);
        }
    }
}
