namespace Atmos
{
    internal struct Temperatures
    {
        internal readonly int Cpu, Gpu;

        internal Temperatures(int cpu, int gpu)
        {
            Cpu = cpu;
            Gpu = gpu;
        }

        public override string ToString()
        {
            return string.Format("CPU {0} C, GPU {1} C", Cpu, Gpu);
        }
    }
}
