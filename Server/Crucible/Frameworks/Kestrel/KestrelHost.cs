using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

using Server.Crucible.Frameworks.Kestrel.Modules.Status;

namespace Server.Crucible.Frameworks.Kestrel
{
    public static class KestrelHost
    {
        private static IHost _host;
        private static bool _running;

        public static bool Running => _running;

        [CallPriority(2000)]
        public static void Initialize()
        {
            _ = Task.Run(StartAsync);
        }

        public static async Task StartAsync()
        {
            if (_running)
            {
                return;
            }

            _host = Host.CreateDefaultBuilder()
                .ConfigureWebHostDefaults(webBuilder =>
                {
                    webBuilder.UseKestrel(options =>
                    {
                        options.ListenAnyIP(5000);
                    });

                    webBuilder.Configure(app =>
                    {
                        app.Run(HandleRequestAsync);
                    });
                })
                .Build();

            _running = true;

            Console.WriteLine(
                "KestrelHost: Listening on http://0.0.0.0:5000");

            await _host.RunAsync();
        }

        private static async Task HandleRequestAsync(
            HttpContext context)
        {
            string path =
                context.Request.Path.Value?
                    .ToLowerInvariant() ?? "/";

            if (path.StartsWith("/css/"))
            {
                await HandleCssAsync(context, path);
                return;
            }

            string pageFile;

            switch (path)
            {
                case "/":
                    pageFile = "home.html";
                    break;

                case "/status":
                    pageFile = "status.html";
                    break;

                case "/journal":
                    pageFile = "journal.html";
                    break;

                case "/spawn":
                case "/spawn-manager":
                    pageFile = "spawn-manager.html";
                    break;

                case "/prototyping-lab":
                    pageFile = "prototyping-lab.html";
                    break;

                case "/quest-engine":
                    pageFile = "quest-engine.html";
                    break;

                case "/event-engine":
                    pageFile = "event-engine.html";
                    break;

                default:
                    pageFile = "notfound.html";
                    break;
            }

            string fullPath =
                Path.Combine(
                    Core.BaseDirectory,
                    "Server",
                    "Crucible",
                    "Pages",
                    pageFile);

            string html =
                File.Exists(fullPath)
                    ? File.ReadAllText(fullPath)
                    : $"<h1>Missing Page</h1><p>{fullPath}</p>";

            html = TokenRenderer.Render(
                html,
                GlobalTokens.Get());

            context.Response.ContentType =
                "text/html";

            await context.Response.WriteAsync(html);
        }

        private static async Task HandleCssAsync(
            HttpContext context,
            string path)
        {
            string cssPath =
                Path.Combine(
                    Core.BaseDirectory,
                    "Server",
                    "Crucible",
                    "Pages",
                    path.TrimStart('/')
                        .Replace('/',
                            Path.DirectorySeparatorChar));

            if (!File.Exists(cssPath))
            {
                context.Response.StatusCode = 404;
                return;
            }

            context.Response.ContentType = "text/css";

            await context.Response.WriteAsync(
                File.ReadAllText(cssPath));
        }
    }
}