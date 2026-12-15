namespace Atmos
{
    // A new stream always starts with a keepalive and a fresh frame.
    internal sealed class FrameStream
    {
        private readonly AtmosHid screen;
        private byte[] jpeg;
        private int angle;
        private long heartbeat;
        private Temperatures last;

        internal FrameStream(AtmosHid screen) { this.screen = screen; }

        internal bool Update(Temperatures t, int rotation, long now)
        {
            bool changed = jpeg == null || rotation != angle || t.Cpu != last.Cpu || t.Gpu != last.Gpu;
            if (changed)
            {
                jpeg = Face.Render(t, rotation);
                angle = rotation;
                last = t;
            }
            bool due = now >= heartbeat;
            if (due)
            {
                screen.KeepAlive();
                heartbeat = now + 2800;
            }
            if (!due && !changed) return false;
            screen.SendFrame(jpeg);
            return true;
        }
    }
}
