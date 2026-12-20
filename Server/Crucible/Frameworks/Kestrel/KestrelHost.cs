// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Server.Crucible.Audit;
using Server.Crucible.Frameworks.Kestrel.Modules.Status;
using Server.Crucible.Kestrel;

namespace Server.Crucible.Frameworks.Kestrel
{
    public static class KestrelHost
    {
        //
        // A handler that waits on the shard must not wait for ever. A
        // response that never finishes is what Kestrel prints as
        // "application never completed" at critical level, and the page is
        // left with a request that never answers. The wait is closed here
        // with an aborted connection instead.
        //
        private const int RequestTimeoutSeconds = 30;

        private const int HttpPort = 5000;

        private static IHost _host;
        private static bool _running;

        private static int _httpsPort;
        private static bool _httpsListening;
        private static bool _redirectHttpToHttps;

        //
        // Kestrel.WebAccountCreation=True serves the public /register page and
        // turns off automatic account creation at game login. False closes
        // /register and leaves the old game-login method in charge.
        //
        private static readonly bool WebAccountCreation =
            Config.Get("Kestrel.WebAccountCreation", true);

        public static bool WebAccountCreationEnabled => WebAccountCreation;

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

            //
            // HTTPS is optional. Without a certificate the pages are served
            // over plain HTTP and the console says so, because a sign in then
            // crosses the network in clear text.
            //
            int httpsPort = Config.Get("Kestrel.HttpsPort", 0);
            string certificatePath = Config.Get("Kestrel.CertificatePath", String.Empty);
            string certificatePassword = Config.Get("Kestrel.CertificatePassword", String.Empty);
            bool httpsListening = false;

            if (httpsPort > 0 && !String.IsNullOrWhiteSpace(certificatePath))
            {
                certificatePath = Path.IsPathRooted(certificatePath)
                    ? certificatePath
                    : Path.Combine(Core.BaseDirectory, certificatePath);

                if (File.Exists(certificatePath))
                {
                    httpsListening = true;
                }
                else
                {
                    Console.WriteLine(
                        "KestrelHost: Certificate not found at " + certificatePath +
                        "; HTTPS is off.");
                }
            }

            _httpsPort = httpsPort;
            _httpsListening = httpsListening;

            //
            // With a certificate the plain HTTP port answers with a redirect
            // and nothing else, so the sign in form is never served in clear
            // text. Turned off for a reverse proxy, which forwards plain HTTP
            // after ending TLS itself.
            //
            _redirectHttpToHttps =
                Config.Get("Kestrel.RedirectHttpToHttps", true);

            _host = Host.CreateDefaultBuilder()
                .ConfigureLogging(logging =>
                {
                    //
                    // The default builder prints every request twice
                    // ("Request starting" / "Request finished") at
                    // information level. The spawn manager polls twice a
                    // second, which drowns the shard's own output.
                    // Warnings and errors, including Kestrel's transport
                    // warnings, still reach the console.
                    //
                    logging.ClearProviders();
                    logging.AddConsole();
                    logging.SetMinimumLevel(LogLevel.Warning);
                })
                .ConfigureWebHostDefaults(webBuilder =>
                {
                    webBuilder.UseKestrel(options =>
                    {
                        options.ListenAnyIP(HttpPort);

                        if (httpsListening)
                        {
                            options.ListenAnyIP(
                                httpsPort,
                                listen => listen.UseHttps(
                                    certificatePath,
                                    certificatePassword));
                        }
                    });

                    webBuilder.Configure(app =>
                    {
                        app.Run(HandleRequestAsync);
                    });
                })
                .Build();

            //
            // Sessions from the last run are read here, after the accounts are
            // loaded and before the first request: a rebuild no longer signs
            // every staff member out. The rank is read from the account, so a
            // demotion takes effect at the next start.
            //
            int restoredSessions = WebSessions.LoadFromDisk();

            if (restoredSessions > 0)
            {
                Console.WriteLine(
                    "KestrelHost: " + restoredSessions +
                    " web session(s) restored from " + SessionStore.FilePath + ".");
            }

            _running = true;

            Console.WriteLine(
                "KestrelHost: Listening on http://0.0.0.0:" + HttpPort);

            if (httpsListening)
            {
                Console.WriteLine(
                    "KestrelHost: Listening on https://0.0.0.0:" + httpsPort);

                if (_redirectHttpToHttps)
                {
                    Console.WriteLine(
                        "KestrelHost: http://0.0.0.0:" + HttpPort +
                        " redirects to HTTPS; no page or sign in is served over " +
                        "plain HTTP.");
                }
            }
            else
            {
                Console.WriteLine(
                    "KestrelHost: No HTTPS endpoint. Sign-in passwords cross " +
                    "the network in clear text; see Config/Kestrel.cfg.");
            }

            await _host.RunAsync();
        }

        //
        // The panel's own pages carry their script and style in a <style> or
        // <script> block and load nothing from another host. Scripts need the
        // per-answer nonce that AddScriptNonce puts on every <script> tag, so
        // an injected script without the nonce does not run; styles keep
        // 'unsafe-inline' because they carry no script. A host added to a page
        // later needs its entry here, or the browser refuses it and the page
        // shows a blank box where the picture was.
        //
        private static string ContentSecurityPolicy(string scriptNonce)
        {
            return
                "default-src 'self'; " +
                "img-src 'self' data:; " +
                "style-src 'self' 'unsafe-inline'; " +
                "script-src 'self' 'nonce-" + scriptNonce + "'; " +
                "connect-src 'self'; " +
                "font-src 'self'; " +
                "object-src 'none'; " +
                "base-uri 'none'; " +
                "form-action 'self'; " +
                "frame-ancestors 'none'";
        }

        //
        // Framing is refused twice on purpose: X-Frame-Options is what an old
        // browser reads, and frame-ancestors in the policy is what a current one
        // reads. nosniff stops a browser from guessing a type and running a
        // text file as a script.
        //
        private static void ApplySecurityHeaders(HttpContext context, string scriptNonce)
        {
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["X-Frame-Options"] = "DENY";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers["Content-Security-Policy"] = ContentSecurityPolicy(scriptNonce);
        }

        //
        // Same page on the TLS port, so a typed http:// address lands on the
        // encrypted one. 308 keeps the method and the body, which a browser
        // that posted a form to the wrong address needs.
        //
        private static void RedirectToHttps(HttpContext context)
        {
            string host = context.Request.Host.Host;

            if (String.IsNullOrEmpty(host))
            {
                host = "localhost";
            }

            string port = _httpsPort == 443 ? String.Empty : ":" + _httpsPort;

            string path = context.Request.Path.Value ?? "/";
            string query = context.Request.QueryString.Value ?? String.Empty;

            context.Response.StatusCode = StatusCodes.Status308PermanentRedirect;
            context.Response.Headers["Cache-Control"] = "no-store";
            context.Response.Headers["Location"] =
                "https://" + host + port + path + query;
        }

        private static async Task HandleRequestAsync(
            HttpContext context)
        {
            //
            // Every answer carries these, including the plain HTTP redirect
            // below: the panel cannot be framed by another site, and its pages
            // load only from itself.
            //
            string scriptNonce = CreateScriptNonce();

            ApplySecurityHeaders(context, scriptNonce);

            string requestPath =
                context.Request.Path.Value?
                    .ToLowerInvariant() ?? "/";

            //
            // A request that arrives over plain HTTP leaves with a redirect
            // before it reaches a page, an API or the sign in form.
            //
            // The token endpoints are the exception: a redirect drops the
            // X-Agent-Token / X-Discord-Token header, so the caller would get
            // an unexplained 401 after following it. They get one JSON answer
            // naming HTTPS instead, and no token is accepted in clear text.
            //
            if (_httpsListening && _redirectHttpToHttps && !context.Request.IsHttps)
            {
                if (requestPath.StartsWith("/api/agent/", StringComparison.OrdinalIgnoreCase) ||
                    requestPath.StartsWith("/api/discord/", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.StatusCode = 426;
                    context.Response.ContentType = "application/json";
                    context.Response.Headers["Cache-Control"] = "no-store";

                    await context.Response.WriteAsync(
                        "{\"ok\":false,\"error\":\"Use HTTPS on port " +
                        _httpsPort +
                        "; the plain HTTP port does not forward the token header.\"}");

                    return;
                }

                RedirectToHttps(context);

                return;
            }

            string path = requestPath;

            WebSession session = WebSessions.FromRequest(context);

            if (!await AuthorizeAsync(context, path, session))
            {
                return;
            }

            //
            // Framework supplied endpoints first.
            //
            for (int index = 0; index < Apis.Length; index++)
            {
                IKestrelApi api = Apis[index];

                if (!api.CanHandle(path))
                {
                    continue;
                }

                try
                {
                    Task handling = api.HandleAsync(context, path);

                    using (var timeout = new System.Threading.CancellationTokenSource())
                    {
                        Task delay = Task.Delay(
                            TimeSpan.FromSeconds(RequestTimeoutSeconds),
                            timeout.Token);

                        Task finished = await Task.WhenAny(handling, delay);

                        timeout.Cancel();

                        if (finished != handling)
                        {
                            Console.WriteLine(
                                $"[Kestrel] {api.Name} did not answer {path} " +
                                $"in {RequestTimeoutSeconds}s; connection closed.");

                            context.Abort();

                            return;
                        }
                    }

                    await handling;
                }
                catch (Exception ex)
                {
                    Console.WriteLine(
                        $"[Kestrel] {api.Name} failed: {ex}");

                    if (!context.Response.HasStarted)
                    {
                        context.Response.StatusCode = 500;
                        context.Response.ContentType = "application/json";

                        await context.Response.WriteAsync(
                            "{\"error\":\"request failed\"}");
                    }
                    else
                    {
                        //
                        // A started response cannot take a status now. Ending
                        // the connection is the only way to close it, and an
                        // unfinished response is what Kestrel reports as
                        // "application never completed".
                        //
                        context.Abort();
                    }
                }

                return;
            }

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

                case "/login":
                case "/signin":
                    pageFile = "login.html";
                    break;

                case "/register":
                    pageFile = WebAccountCreation ? "register.html" : "notfound.html";
                    break;

                case "/status":
                    pageFile = "status.html";
                    break;

                case "/my-characters":
                    pageFile = "my-characters.html";
                    break;

                case "/account":
                    pageFile = "account.html";
                    break;

                case "/journal":
                    pageFile = "journal.html";
                    break;

                case "/feed":
                    pageFile = "feed.html";
                    break;

                case "/console":
                    pageFile = "console.html";
                    break;

                case "/config":
                    pageFile = "config.html";
                    break;

                case "/accounts":
                    pageFile = "accounts.html";
                    break;

                //
                // One page file serves every guide: the address picks
                // the article, so each tool has its own link and the
                // navigation is written once.
                //
                //
                // The command reference and the guides describe staff tools,
                // so RequiredAccess names both at Seer: the menu entry hides
                // below that rank and the address is refused.
                //
                case "/commands":
                    pageFile = "commands.html";
                    break;

                case "/documentation":
                case "/documentation/prototyping-lab":
                case "/documentation/spawn-manager":
                case "/documentation/quest-engine":
                case "/documentation/event-engine":
                case "/documentation/tribe-tools":
                    pageFile = "documentation.html";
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

                case "/tribe-tools":
                    pageFile = "tribe-tools.html";
                    break;

                case "/wanda":
                    pageFile = "wanda.html";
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

            //
            // The status tokens come from the snapshot GlobalTokens
            // publishes on the game thread once a second, so a page
            // render does not cross the queue at all.
            //
            html = TokenRenderer.Render(
                html,
                GlobalTokens.Get());

            //
            // Website (Links.Roadmap) and Community read their address from Config/Links.cfg.
            //
            html = ApplyConfigurableLinks(html);

            html = ApplyRegistrationLink(html);

            html = HideInaccessibleLinks(
                html,
                session);

            html = AddCsrfToken(html, session);

            //
            // The sidebar is a drawer on a phone, and a drawer needs a
            // handle. Every page carries the same sidebar, so the bar is
            // added here, once, and only to a page that has a sidebar to
            // open.
            //
            html = AddMobileBar(html);

            context.Response.ContentType =
                "text/html";

            //
            // Pages are read from disk on every request, so a stale copy
            // in the browser is never wanted: an edit to Pages/*.html must
            // show on the next reload.
            //
            context.Response.Headers["Cache-Control"] = "no-store";

            html = AddScriptNonce(html, scriptNonce);

            await context.Response.WriteAsync(html);
        }

        //
        // One fresh nonce per answer. Every <script> tag the page delivers gets
        // it, including the block AddCsrfToken injects and the mobile bar, so
        // the policy can refuse any script that a later injection adds without
        // it. The pages use no inline event-handler attributes, which a nonce
        // cannot cover.
        //
        private static readonly Regex ScriptTagPattern = new Regex(
            "<script(?=[\\s>])",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static string CreateScriptNonce()
        {
            byte[] bytes = new byte[16];

            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }

            return Convert.ToBase64String(bytes);
        }

        internal static string AddScriptNonce(string html, string nonce)
        {
            if (String.IsNullOrEmpty(html) || String.IsNullOrEmpty(nonce))
            {
                return html;
            }

            return ScriptTagPattern.Replace(
                html,
                match => match.Value + " nonce=\"" + nonce + "\"");
        }

        private const string CsrfHeaderName = "X-CSRF-Token";

        private static bool IsSafeMethod(string method)
        {
            return String.Equals(method, "GET", StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(method, "OPTIONS", StringComparison.OrdinalIgnoreCase);
        }

        //
        // Everything except the sign in page, its assets and the auth
        // endpoints requires a valid game account session.
        //
        // A signed-in request that changes state must also carry the session's
        // CSRF token. It runs before IsPublic so the public /api/auth/ routes
        // are covered when the caller is signed in, such as logout and the
        // password change. A visitor with no session, such as a sign-in or
        // registration, has no session token and is left to the route.
        //
        private static async Task<bool> AuthorizeAsync(
            HttpContext context,
            string path,
            WebSession session)
        {
            if (session != null &&
                !IsSafeMethod(context.Request.Method) &&
                !WebSessions.ValidateCsrf(
                    session,
                    context.Request.Headers[CsrfHeaderName].ToString()))
            {
                PanelAudit.Record(
                    session.Username,
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    context.Request.Method,
                    path,
                    "refused",
                    "Missing or invalid CSRF token.");

                context.Response.StatusCode = 403;
                context.Response.ContentType = "application/json";
                context.Response.Headers["Cache-Control"] = "no-store";

                await context.Response.WriteAsync(
                    "{\"ok\":false,\"error\":\"The CSRF token is missing or stale. Reload the page and try again.\"}");

                return false;
            }

            if (IsPublic(path))
            {
                return true;
            }

            bool isApi =
                path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase);

            if (session == null)
            {
                if (isApi)
                {
                    context.Response.StatusCode = 401;
                    context.Response.ContentType = "application/json";
                    context.Response.Headers["Cache-Control"] = "no-store";

                    await context.Response.WriteAsync(
                        "{\"ok\":false,\"error\":\"Not signed in.\",\"login\":\"/login\"}");
                }
                else
                {
                    string next = Uri.EscapeDataString(
                        path + context.Request.QueryString.Value);

                    context.Response.StatusCode = 302;
                    context.Response.Headers["Location"] = "/login?next=" + next;
                }

                return false;
            }

            AccessLevel required = RequiredAccess(path);

            if (session.AccessLevel >= required)
            {
                return true;
            }

            if (isApi)
            {
                context.Response.StatusCode = 403;
                context.Response.ContentType = "application/json";
                context.Response.Headers["Cache-Control"] = "no-store";

                await context.Response.WriteAsync(
                    "{\"ok\":false,\"error\":\"This account does not have " +
                    required +
                    " access.\",\"login\":\"/login\"}");
            }
            else
            {
                //
                // A page above the account's rank goes back to the home page.
                // The sidebar never shows such an entry, so this is a typed
                // address or an old bookmark; the home page is where the
                // account can go, and a redirect says that without a dead end.
                // The API keeps its 403, so a script gets a reason and not a
                // page of HTML.
                //
                context.Response.StatusCode = 302;
                context.Response.Headers["Location"] = "/";
                context.Response.Headers["Cache-Control"] = "no-store";
            }

            return false;
        }

        //
        // The spawn manager and the Prototyping Lab are staff only:
        // both write content definitions. The Lab sits one rank higher
        // (Seer) because a definition is an arbitrary compiled type
        // plus a behaviour graph. Everything else in the WebUX is
        // available to any signed in account.
        //
        private static AccessLevel RequiredAccess(string path)
        {
            if (path.Equals("/prototyping-lab", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/api/proto/", StringComparison.OrdinalIgnoreCase))
            {
                return WebSessions.LabMinimumAccess;
            }

            if (path.Equals("/quest-engine", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/api/quests/", StringComparison.OrdinalIgnoreCase))
            {
                // Quest documents are authored content in the same
                // Encyclopedia/ store as the Lab, so the builder sits at
                // the same rank and its menu entry hides below it.
                return WebSessions.LabMinimumAccess;
            }

            if (path.Equals("/event-engine", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/api/events/", StringComparison.OrdinalIgnoreCase))
            {
                // Event documents are authored content that also touches
                // running world state (spawn groups), so the builder sits
                // at the same rank as the quest builder.
                return WebSessions.LabMinimumAccess;
            }

            if (path.Equals("/wanda", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/api/wanda/", StringComparison.OrdinalIgnoreCase))
            {
                // Wanda scenes are authored content stored in
                // Encyclopedia/decorations beside the event and quest
                // documents, and the upload is the gate that lets a scene
                // reach the shard at all. Same rank as the other content
                // builders.
                return WebSessions.LabMinimumAccess;
            }

            //
            // The journal is staff information: it names accounts and
            // content ids, so it sits with the builders rather than with
            // the player-facing pages.
            //
            if (path.Equals("/journal", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/api/journal/", StringComparison.OrdinalIgnoreCase))
            {
                return WebSessions.MinimumAccess;
            }

            //
            // The shard feed is the console: it names accounts on the login
            // lines, paths in the web lines and exception text. Staff only,
            // at the same rank as the journal.
            //
            if (path.Equals("/feed", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/api/feed/", StringComparison.OrdinalIgnoreCase))
            {
                return WebSessions.MinimumAccess;
            }

            //
            // The kept versions of a content document are read by the four
            // editors, and a Seer is who edits them, so this sits with the
            // builders rather than with the Journal's audit trail.
            //
            if (path.StartsWith("/api/history/", StringComparison.OrdinalIgnoreCase))
            {
                return WebSessions.LabMinimumAccess;
            }

            //
            // The command box runs the allowlisted event and quest commands,
            // so it sits with the journal and the feed rather than with the
            // player pages. The table itself checks each row's rank again.
            //
            if (path.Equals("/console", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/api/console/", StringComparison.OrdinalIgnoreCase))
            {
                return WebSessions.MinimumAccess;
            }

            if (path.Equals("/tribe-tools", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/api/tribes/", StringComparison.OrdinalIgnoreCase))
            {
                // The tribe tool writes Data/Tribes.json, a shard-wide
                // opposition table every creature consults: same rank as
                // the other content builders.
                return WebSessions.LabMinimumAccess;
            }

            //
            // A queued restore replaces Saves/ at the next start, which is the
            // whole world, so these routes sit with the config page: Owner only.
            // A kept copy also writes a full world to disk.
            //
            if (path.StartsWith("/api/backups/", StringComparison.OrdinalIgnoreCase))
            {
                return WebSessions.OwnerMinimumAccess;
            }

            //
            // The config page edits the files the shard reads at start up.
            // A wrong value in one of them can stop the next boot or lock
            // every account out of the panel, so it sits above every other
            // page: Owner only, which also refuses Developer and CoOwner.
            //
            if (path.Equals("/config", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/api/config/", StringComparison.OrdinalIgnoreCase))
            {
                return WebSessions.OwnerMinimumAccess;
            }

            //
            // The account list names every account and can sign its web
            // sessions out, so it sits with the config page at Owner only.
            // The list route keeps the /api/auth/ prefix and checks the rank
            // itself, the same way the sign-out-all route does.
            //
            if (path.Equals("/accounts", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("/api/auth/accounts", StringComparison.OrdinalIgnoreCase))
            {
                return WebSessions.OwnerMinimumAccess;
            }

            //
            // The script index is the Lab's type list, so it sits at the
            // Lab's rank. The rule lives here with the rest: an endpoint
            // that carries its own level is one rename away from being
            // open to every signed in account, because everything the
            // host does not name falls through at Player.
            //
            if (path.StartsWith("/api/scripts/", StringComparison.OrdinalIgnoreCase))
            {
                return WebSessions.LabMinimumAccess;
            }

            //
            // The command reference and the in-browser guides name staff tools
            // and the ranks that may run them, so a player gets neither entry
            // in the sidebar and neither address is served. The gate is the
            // first staff rank, so every rank above it keeps the pages it had.
            //
            if (path.Equals("/commands", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("/documentation", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/documentation/", StringComparison.OrdinalIgnoreCase))
            {
                return WebSessions.MinimumAccess;
            }

            if (path.Equals("/spawn", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("/spawn-manager", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/spawn/", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/api/spawn/", StringComparison.OrdinalIgnoreCase))
            {
                return WebSessions.MinimumAccess;
            }

            return AccessLevel.Player;
        }

        private static readonly Regex NavLinkPattern = new Regex(
            "<a\\b[^>]*\\bhref=\"(?<href>[^\"]*)\"[^>]*>.*?</a>",
            RegexOptions.IgnoreCase |
            RegexOptions.Singleline |
            RegexOptions.Compiled);

        private static readonly Regex ConfigurableLinkPattern = new Regex(
            "<a\\s[^>]*\\bhref=\"(?<href>[^\"]*)\"[^>]*\\bdata-config-link=\"(?<key>[^\"]+)\"[^>]*>.*?</a>",
            RegexOptions.IgnoreCase |
            RegexOptions.Singleline |
            RegexOptions.Compiled);

        //
        // Website (Links.Roadmap) and Community have no page here: they point wherever
        // the shard owner keeps them, and the address comes from
        // Config/Links.cfg. Each anchor names the key that supplies its
        // href, so the sidebar stays one block on every page and an unset
        // or unusable value removes the entry instead of leaving a link
        // that leads to the "not found" page.
        //
        private static string ApplyConfigurableLinks(string html)
        {
            if (string.IsNullOrEmpty(html) ||
                html.IndexOf(
                    "data-config-link",
                    StringComparison.OrdinalIgnoreCase) < 0)
            {
                return html;
            }

            //
            // A page can be requested before anything else touches Config.
            //
            Config.Load();

            return ConfigurableLinkPattern.Replace(
                html,
                match =>
                {
                    Config.Entry entry =
                        Config.Find(match.Groups["key"].Value);

                    string url =
                        entry != null && !entry.UseDefault
                            ? entry.Value?.Trim()
                            : null;

                    bool external =
                        url != null &&
                        (url.StartsWith(
                             "https://",
                             StringComparison.OrdinalIgnoreCase) ||
                         url.StartsWith(
                             "http://",
                             StringComparison.OrdinalIgnoreCase));

                    //
                    // Only an absolute address or a rooted path is used:
                    // an entry is a promise, so an unrecognised value
                    // removes it rather than guessing a target.
                    //
                    if (string.IsNullOrEmpty(url) ||
                        (!external &&
                         (url.Length < 2 ||
                          url[0] != '/' ||
                          url[1] == '/')))
                    {
                        return string.Empty;
                    }

                    string oldHref =
                        "href=\"" + match.Groups["href"].Value + "\"";

                    string newHref =
                        "href=\"" +
                        System.Net.WebUtility.HtmlEncode(url) +
                        "\"";

                    string anchor = match.Value.Replace(oldHref, newHref);

                    if (!external)
                    {
                        return anchor;
                    }

                    //
                    // An owner's site opens beside the shard, never in place
                    // of a page that holds an unsaved edit.
                    //
                    return Regex.Replace(
                        anchor,
                        "^<a\\b",
                        "<a target=\"_blank\" rel=\"noopener\"",
                        RegexOptions.IgnoreCase);
                });
        }

        //
        // A menu entry is a promise that the page will open. Entries
        // this account cannot use are removed from the HTML that is
        // delivered, instead of being shown and then refused: the
        // sidebar is the same markup on every page, so filtering here
        // keeps the rule in one place. Directly typing the URL sends
        // the account back to the home page.
        //
        private static string HideInaccessibleLinks(
            string html,
            WebSession session)
        {
            if (string.IsNullOrEmpty(html) || session == null)
            {
                return html;
            }

            return NavLinkPattern.Replace(
                html,
                match =>
                {
                    string href = match.Groups["href"].Value;

                    if (href.Length == 0 || href[0] != '/')
                    {
                        return match.Value;
                    }

                    int query = href.IndexOf('?');
                    string path = query >= 0
                        ? href.Substring(0, query)
                        : href;

                    return session.AccessLevel >= RequiredAccess(path)
                        ? match.Value
                        : string.Empty;
                });
        }

        //
        // Below 900px the sidebar slides out of sight. Without a handle
        // the page then has no navigation at all, so the bar comes from
        // one file and goes into every page that has a sidebar.
        //
        private static readonly Regex BodyTagPattern =
            new Regex("<body[^>]*>", RegexOptions.IgnoreCase);

        private static readonly Regex HeadTagPattern =
            new Regex("<head[^>]*>", RegexOptions.IgnoreCase);

        private static readonly Regex CharsetMetaPattern =
            new Regex("<meta\\s+charset\\s*=[^>]*>", RegexOptions.IgnoreCase);

        //
        // Every signed-in page carries its session's CSRF token in a meta tag,
        // and one small wrapper adds it to every same-origin fetch that is not
        // a GET, HEAD or OPTIONS. The pages keep their own fetch calls, so a
        // save route, a restore, a command or a password change cannot be
        // forged by another site and no page has to repeat the header setup.
        //
        // The block goes after the charset meta tag, because a browser reads
        // the charset only within the first 1024 bytes. It never goes to a
        // cross-origin URL, which the policy already refuses, so a future
        // external call cannot leak the token.
        //
        private const string CsrfFetchScript =
            "<script>\r\n" +
            "(function () {\r\n" +
            "  var meta = document.querySelector('meta[name=\"csrf-token\"]');\r\n" +
            "  if (!meta || !window.fetch) { return; }\r\n" +
            "  var token = meta.getAttribute('content');\r\n" +
            "  if (!token) { return; }\r\n" +
            "  var nativeFetch = window.fetch;\r\n" +
            "  window.fetch = function (input, init) {\r\n" +
            "    var method = String((init && init.method) || (input && input.method) || 'GET').toUpperCase();\r\n" +
            "    if (method === 'GET' || method === 'HEAD' || method === 'OPTIONS') {\r\n" +
            "      return nativeFetch.call(window, input, init);\r\n" +
            "    }\r\n" +
            "    var raw = typeof input === 'string' ? input : (input && (input.url || input.href)) || '';\r\n" +
            "    var target;\r\n" +
            "    try { target = new URL(raw, window.location.href); }\r\n" +
            "    catch (e) { return nativeFetch.call(window, input, init); }\r\n" +
            "    if (target.origin !== window.location.origin) {\r\n" +
            "      return nativeFetch.call(window, input, init);\r\n" +
            "    }\r\n" +
            "    var options = Object.assign({}, init || {});\r\n" +
            "    var headers = new Headers(options.headers || (input && input.headers) || undefined);\r\n" +
            "    if (!headers.has('X-CSRF-Token')) { headers.set('X-CSRF-Token', token); }\r\n" +
            "    options.headers = headers;\r\n" +
            "    return nativeFetch.call(window, input, options);\r\n" +
            "  };\r\n" +
            "})();\r\n" +
            "</script>";

        private static string AddCsrfToken(string html, WebSession session)
        {
            if (session == null || String.IsNullOrEmpty(html))
            {
                return html;
            }

            string token = WebSessions.CsrfToken(session);

            if (String.IsNullOrEmpty(token))
            {
                return html;
            }

            Match anchor = CharsetMetaPattern.Match(html);

            if (!anchor.Success)
            {
                anchor = HeadTagPattern.Match(html);
            }

            if (!anchor.Success)
            {
                return html;
            }

            string block =
                "\r\n<meta name=\"csrf-token\" content=\"" + token + "\">\r\n" +
                CsrfFetchScript + "\r\n";

            return html.Insert(anchor.Index + anchor.Length, block);
        }

        private static string AddMobileBar(string html)
        {
            if (string.IsNullOrEmpty(html) ||
                html.IndexOf("id=\"sidebar\"", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return html;
            }

            string barPath =
                Path.Combine(
                    Core.BaseDirectory,
                    "Server",
                    "Crucible",
                    "Pages",
                    "mobile-bar.html");

            if (!File.Exists(barPath))
            {
                return html;
            }

            Match body = BodyTagPattern.Match(html);

            if (!body.Success)
            {
                return html;
            }

            string bar = File.ReadAllText(barPath);

            //
            // Tapping beside the open drawer closes it, so the page needs
            // the shade for the script to find. Most pages ship it; the
            // bar brings one where it is missing.
            //
            if (html.IndexOf("id=\"sidebarOverlay\"", StringComparison.OrdinalIgnoreCase) < 0)
            {
                bar +=
                    "\r\n<div id=\"sidebarOverlay\" class=\"sidebar-overlay\"></div>\r\n";
            }

            return html.Insert(
                body.Index + body.Length,
                bar);
        }

        private static readonly Regex RegistrationLinkPattern = new Regex(
            "<p\\b[^>]*\\bdata-registration-link\\b[^>]*>.*?</p>",
            RegexOptions.IgnoreCase |
            RegexOptions.Singleline |
            RegexOptions.Compiled);

        //
        // The Create an account link on the sign in page is removed when the
        // WebUX registration switch is off, so the page does not offer a dead
        // route.
        //
        private static string ApplyRegistrationLink(string html)
        {
            if (WebAccountCreation ||
                string.IsNullOrEmpty(html) ||
                html.IndexOf(
                    "data-registration-link",
                    StringComparison.OrdinalIgnoreCase) < 0)
            {
                return html;
            }

            return RegistrationLinkPattern.Replace(html, string.Empty);
        }

        private static bool IsPublic(string path)
        {
            switch (path)
            {
                case "/login":
                case "/signin":
                case "/favicon.ico":
                    return true;

                case "/register":
                    //
                    // The registration page is for visitors with no account.
                    // It is public only while the switch is on; when it is
                    // off it is treated like any other protected page.
                    //
                    return WebAccountCreation;
            }

            //
            // Two paths check for themselves instead of a session.
            //
            // /api/discord/ is the shard status a Discord bot polls. A bot has
            // no game account, so the endpoint checks the token from
            // Config/Discord.cfg itself, and stays closed until
            // Discord.Enabled and Discord.Token are both set.
            //
            // /api/agent/ is the read-only bridge for a tool on this machine.
            // AgentAccess requires the loopback address and the token from
            // Config/Agent.token, so an account is not what it is for.
            //
            return path.StartsWith("/css/", StringComparison.OrdinalIgnoreCase) ||
                   path.StartsWith("/api/auth/", StringComparison.OrdinalIgnoreCase) ||
                   path.StartsWith("/api/discord/", StringComparison.OrdinalIgnoreCase) ||
                   path.StartsWith("/api/agent/", StringComparison.OrdinalIgnoreCase);
        }

        private static readonly object _apiLock = new object();

        private static IKestrelApi[] _apis;

        private static IKestrelApi[] Apis
        {
            get
            {
                if (_apis != null)
                {
                    return _apis;
                }

                lock (_apiLock)
                {
                    if (_apis != null)
                    {
                        return _apis;
                    }

                    var apis = new List<IKestrelApi>();

                    Assembly[] assemblies =
                        ScriptCompiler.Assemblies;

                    if (assemblies == null ||
                        assemblies.Length == 0)
                    {
                        assemblies = new[]
                        {
                            typeof(KestrelHost).Assembly
                        };
                    }

                    foreach (Assembly assembly in assemblies.Distinct())
                    {
                        Type[] types;

                        try
                        {
                            types = assembly.GetTypes();
                        }
                        catch (ReflectionTypeLoadException ex)
                        {
                            types = ex.Types
                                .Where(t => t != null)
                                .ToArray();
                        }

                        foreach (Type type in types)
                        {
                            if (!typeof(IKestrelApi).IsAssignableFrom(type) ||
                                type.IsAbstract ||
                                type.IsInterface)
                            {
                                continue;
                            }

                            try
                            {
                                apis.Add(
                                    (IKestrelApi)Activator.CreateInstance(type));
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine(
                                    $"[Kestrel] Could not create API [{type.Name}]: {ex.Message}");
                            }
                        }
                    }

                    _apis = apis.ToArray();

                    return _apis;
                }
            }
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