using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Diagnostics;
using Server.Crucible.Frameworks.Kestrel.Modules.Status;

namespace Server.Crucible.Frameworks.Kestrel
{
    public static class KestrelHost
    {
        [CallPriority(2000)]
        public static void Initialize()
        {
            Start();
        }
        private static HttpListener _listener;
        private static bool _running;

        public static bool Running => _running;

        public static void Start()
        {
            if (_running)
            {
                return;
            }

            _listener = new HttpListener();

            _listener.Prefixes.Add("http://localhost:5000/");

            _listener.Start();

            _running = true;

            Console.WriteLine(
                "KestrelHost: Listening on http://localhost:5000/");

            Thread listenerThread =
                new Thread(ListenLoop)
                {
                    IsBackground = true,
                    Name = "Kestrel Host"
                };

            listenerThread.Start();
        }

        private static void ListenLoop()
        {
            while (_running)
            {
                try
                {
                    HttpListenerContext context =
                        _listener.GetContext();

                    HandleRequest(context);
                }
                catch (Exception ex)
                {
                    Console.WriteLine(
                        $"KestrelHost Error: {ex.Message}");
                }
            }
        }

        private static void HandleRequest(
    HttpListenerContext context)
        {
            string path =
                context.Request.Url.AbsolutePath
                    .ToLowerInvariant();

            string pageFile;
            if (path.StartsWith("/css/"))
            {
                string cssPath =
                    Path.Combine(
                        Core.BaseDirectory,
                        "Server",
                        "Crucible",
                        "Pages",
                        path.TrimStart('/')
                            .Replace('/', Path.DirectorySeparatorChar));

                //Console.WriteLine($"CSS Request: {cssPath}");
                if (File.Exists(cssPath))
                {
                    string css =
                        File.ReadAllText(cssPath);

                    byte[] cssBuffer =
                        Encoding.UTF8.GetBytes(css);

                    context.Response.ContentType =
                        "text/css";

                    context.Response.ContentLength64 =
                        cssBuffer.Length;

                    context.Response.OutputStream.Write(
                        cssBuffer,
                        0,
                        cssBuffer.Length);

                    context.Response.OutputStream.Close();
                }
                else
                {
                    context.Response.StatusCode = 404;
                    context.Response.OutputStream.Close();
                }

                return;
            }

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

            //Console.WriteLine($"Path: {fullPath}");

            string html =
                File.Exists(fullPath)
                    ? File.ReadAllText(fullPath)
                    : $"<h1>Missing Page</h1><p>{fullPath}</p>";
            html = TokenRenderer.Render(html, GlobalTokens.Get());

            byte[] buffer =
                Encoding.UTF8.GetBytes(html);

            context.Response.ContentType =
                "text/html";

            context.Response.ContentLength64 =
                buffer.Length;

            context.Response.OutputStream.Write(
                buffer,
                0,
                buffer.Length);

            context.Response.OutputStream.Close();
        }
    }
}
