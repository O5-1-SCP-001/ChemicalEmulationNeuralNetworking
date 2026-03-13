using System;
using CHEMICALEMULATION.ClassLibrary;

namespace CHEMICALEMULATION
{
    internal class Program
    {
        static void Main(string[] args)
        {
            Console.WriteLine("Chemical Emulation Framework");
            Console.WriteLine("Initializing Neural Network Engine...");

            // if --serve requested, start the ASP.NET Core server hosted in this application
            if (args.Length > 0 && args[0].Equals("--serve", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("Starting web server...");
                Server.WebServer.StartAsync(5000).GetAwaiter().GetResult();
                return;
            }

            var engine = new NeuralNetworkEngine();
            engine.Run(args);
        }
    }
}
