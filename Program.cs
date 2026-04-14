using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Topshelf;

namespace ZKTecoWebBridge;

static class Program
{
    [DllImport("kernel32.dll")]
    private static extern bool FreeConsole();

    [STAThread]
    static void Main(string[] args)
    {
        bool isService = !Environment.UserInteractive;
        bool hasArgs = args.Length > 0;

        if (isService || hasArgs)
        {
            // Modo servicio: install / uninstall / start / stop / o corriendo como servicio Windows
            HostFactory.Run(x =>
            {
                x.Service<BiotraWindowsService>(s =>
                {
                    s.ConstructUsing(() => new BiotraWindowsService());
                    s.WhenStarted(svc => svc.Start());
                    s.WhenStopped(svc => svc.Stop());
                });
                x.RunAsLocalSystem();
                x.SetServiceName("BiotraService");
                x.SetDisplayName("Biotra - Lector Biométrico ZKTeco");
                x.SetDescription("Puente WebSocket para lectores ZKTeco. Envía marcajes a http://72.62.97.226/api/biometric/punch");
                x.StartAutomatically();
                x.OnException(ex => Console.WriteLine($"[ERROR] {ex.Message}"));
            });
        }
        else
        {
            // Modo normal: ocultar consola y mostrar ventana Forms
            FreeConsole();
            ApplicationConfiguration.Initialize();
            Application.Run(new Form1());
        }
    }
}
