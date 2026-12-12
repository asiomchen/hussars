using System;
using System.Runtime.InteropServices;
using Hussars.Importer;
using Hussars.Sim;

namespace Hussars.Headless
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            var command = args.Length > 0 ? args[0] : "info";
            switch (command)
            {
                case "info":
                    return Info(args.Length > 1 ? args[1] : null);
                default:
                    Console.Error.WriteLine($"Unknown command '{command}'. Usage: hussars-headless info [game-folder]");
                    return 2;
            }
        }

        private static int Info(string? manualPath)
        {
            Console.WriteLine(EngineInfo.Title);
            Console.WriteLine($"OS:           {RuntimeInformation.OSDescription}");
            Console.WriteLine($"Architecture: {RuntimeInformation.ProcessArchitecture}");
            Console.WriteLine($".NET:         {RuntimeInformation.FrameworkDescription}");
            Console.WriteLine();

            var install = InstallLocator.Find(manualPath);
            if (install == null)
            {
                Console.WriteLine("Cossacks 3 install: NOT FOUND. Looked in:");
                foreach (var (path, source) in InstallLocator.Candidates())
                    Console.WriteLine($"  - {path} ({source})");
                Console.WriteLine($"Pass a folder as an argument or set {InstallLocator.EnvironmentVariable}.");
                return 1;
            }

            Console.WriteLine($"Cossacks 3 install: {install}");
            Console.WriteLine($"  data:          {install.DataDir}");
            Console.WriteLine($"  Windows exe:   {(install.HasWindowsExecutable ? "present" : "absent (not needed)")}");
            return 0;
        }
    }
}
