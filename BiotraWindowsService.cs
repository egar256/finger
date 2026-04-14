using System;

namespace ZKTecoWebBridge
{
    public class BiotraWindowsService
    {
        private BiotraCore _core;

        public void Start()
        {
            _core = new BiotraCore();
            _core.OnLog += msg => Console.WriteLine(msg);
            _core.Start();
        }

        public void Stop()
        {
            _core?.Stop();
        }
    }
}
