using Server.Accounting;
using Server.Commands;
using Server.Engines.Help;
using Server.Network;
using Server.Network.Packets;
using Server.Regions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;

namespace Server.Misc
{
    public enum PasswordProtection
    {
        None,
        Crypt,
        NewCrypt,
        NewSecureCrypt,
        Pbkdf2
    }

    public class AccountHandler
    {
        public static PasswordProtection ProtectPasswords = Config.GetEnum("Accounts.ProtectPasswords", PasswordProtection.NewSecureCrypt);

        //
        // Kestrel.WebAccountCreation=True creates accounts on the WebUX at
        // /register and turns off automatic creation at game login. False is
        // the old method: /register is closed and Accounts.AutoCreateAccounts
        // decides whether a game login creates the account.
        //
        public static readonly bool WebAccountCreationEnabled =
            Config.Get("Kestrel.WebAccountCreation", true);

        private static readonly int MaxAccountsPerIP = Config.Get("Accounts.AccountsPerIp", 1);
        private static readonly bool AutoAccountCreation =
            !WebAccountCreationEnabled && Config.Get("Accounts.AutoCreateAccounts", true);
        private static readonly bool RestrictDeletion = Config.Get("Accounts.RestrictDeletion", !TestCenter.Enabled);
        private static readonly TimeSpan DeleteDelay = Config.Get("Accounts.DeleteDelay", TimeSpan.FromDays(7.0));

        private static readonly CityInfo[] StartingCities =
        {
            new CityInfo("New Haven",   "New Haven Bank",   1150168, 3503,  2574,   14),
            new CityInfo("Yew", "The Empath Abbey", 1075072, 633,   858,    0),
            new CityInfo("Minoc", "The Barnacle", 1075073, 2476,    413,    15),
            new CityInfo("Britain", "The Wayfarer's Inn",   1075074, 1602,  1591,   20),
            new CityInfo("Moonglow",    "The Scholars Inn", 1075075, 4408,  1168,   0),
            new CityInfo("Trinsic", "The Traveler's Inn",   1075076, 1845,  2745,   0),
            new CityInfo("Jhelom", "The Mercenary Inn", 1075078, 1374,  3826,   0),
            new CityInfo("Skara Brae",  "The Falconer's Inn",   1075079, 618,   2234,   0),
            new CityInfo("Vesper", "The Ironwood Inn",  1075080, 2771,  976,    0),
            new CityInfo("Royal City", "Royal City Inn", 1150169, 738, 3486, -19, Map.TerMur)
        };

        private static readonly CityInfo[] SiegeStartingCities =
        {
            new CityInfo("Britain", "The Wayfarer's Inn",   1075074, 1602,  1591,   20, Map.Felucca),
            new CityInfo("Royal City", "Royal City Inn", 1150169, 738, 3486, -19, Map.TerMur)
        };

        private static readonly bool PasswordCommandEnabled = Config.Get("Accounts.PasswordCommandEnabled", false);

        //
        // Applied where a person or a staff tool sets a password. Loading and
        // checking an account is not checked here, so an account created
        // before the policy still signs in with its short password.
        //
        public const int MinimumPasswordLength = 8;

        public static bool IsPasswordLongEnough(string password, out string message)
        {
            if (password != null && password.Length >= MinimumPasswordLength)
            {
                message = null;
                return true;
            }

            message =
                $"Password must be at least {MinimumPasswordLength} characters.";
            return false;
        }

        //
        // A small complexity rule that cannot surprise existing accounts or an
        // operator's test password: the new password must not be the account
        // name itself. Applied where a password is chosen (registration,
        // automatic account creation, Password command), never on sign in.
        //
        public static bool IsPasswordDifferentFromName(
            string username,
            string password,
            out string message)
        {
            if (!String.IsNullOrEmpty(username) &&
                String.Equals(username, password, StringComparison.OrdinalIgnoreCase))
            {
                message = "Password must not be the same as the account name.";
                return false;
            }

            message = null;
            return true;
        }

        public static bool IsPasswordPrintable(string password)
        {
            if (String.IsNullOrEmpty(password))
            {
                return false;
            }

            for (int i = 0; i < password.Length; ++i)
            {
                if (password[i] < 0x20 || password[i] >= 0x7F)
                {
                    return false;
                }
            }

            return true;
        }

        private static readonly char[] m_ForbiddenChars =
        {
            '<', '>', ':', '"', '/', '\\', '|', '?', '*', ' '
        };

        private static AccessLevel m_LockdownLevel;
        private static Dictionary<IPAddress, int> m_IPTable;

        public static AccessLevel LockdownLevel
        {
            get => m_LockdownLevel;
            set => m_LockdownLevel = value;
        }

        public static Dictionary<IPAddress, int> IPTable
        {
            get
            {
                if (m_IPTable == null)
                {
                    m_IPTable = new Dictionary<IPAddress, int>();

                    foreach (IAccount account in Accounts.GetAccounts())
                    {
                        if (account is Account a && a.LoginIPs.Length > 0)
                        {
                            IPAddress ip = a.LoginIPs[0];

                            if (m_IPTable.TryGetValue(ip, out int value))
                            {
                                m_IPTable[ip] = ++value;
                            }
                            else
                            {
                                m_IPTable[ip] = 1;
                            }
                        }
                    }
                }

                return m_IPTable;
            }
        }

        public static void Initialize()
        {
            EventSink.AccountLogin += EventSink_AccountLogin;

            if (PasswordCommandEnabled)
                CommandSystem.Register("Password", AccessLevel.Player, Password_OnCommand);
        }

        [Usage("Password <newPassword> <repeatPassword>")]
        [Description("Changes the password of the commanding players account. Requires the same C-class IP address as the account's creator.")]
        public static void Password_OnCommand(CommandEventArgs e)
        {
            Mobile from = e.Mobile;
            Account acct = from.Account as Account;

            if (acct == null)
                return;

            IPAddress[] accessList = acct.LoginIPs;

            if (accessList.Length == 0)
                return;

            NetState ns = from.NetState;

            if (ns == null)
                return;

            if (e.Length == 0)
            {
                from.SendMessage("You must specify the new password.");
                return;
            }

            if (e.Length == 1)
            {
                from.SendMessage("To prevent potential typing mistakes, you must type the password twice. Use the format:");
                from.SendMessage("Password \"(newPassword)\" \"(repeated)\"");
                return;
            }

            string pass = e.GetString(0);
            string pass2 = e.GetString(1);

            if (pass != pass2)
            {
                from.SendMessage("The passwords do not match.");
                return;
            }

            if (!IsPasswordLongEnough(pass, out string passwordMessage))
            {
                from.SendMessage(passwordMessage);
                return;
            }

            if (!IsPasswordDifferentFromName(acct.Username, pass, out string nameMessage))
            {
                from.SendMessage(nameMessage);
                return;
            }

            bool isSafe = true;

            for (int i = 0; isSafe && i < pass.Length; ++i)
                isSafe = pass[i] >= 0x20 && pass[i] < 0x7F;

            if (!isSafe)
            {
                from.SendMessage("That is not a valid password.");
                return;
            }

            try
            {
                IPAddress ipAddress = ns.Address;

                if (Utility.IPMatchClassC(accessList[0], ipAddress))
                {
                    acct.SetPassword(pass);
                    from.SendMessage("The password to your account has changed.");
                }
                else
                {
                    PageEntry entry = PageQueue.GetEntry(from);

                    if (entry != null)
                    {
                        if (entry.Message.StartsWith("[Automated: Change Password]"))
                            from.SendMessage("You already have a password change request in the help system queue.");
                        else
                            from.SendMessage("Your IP address does not match that which created this account.");
                    }
                    else if (PageQueue.CheckAllowedToPage(from))
                    {
                        from.SendMessage("Your IP address does not match that which created this account.  A page has been entered into the help system on your behalf.");

                        from.SendLocalizedMessage(501234, "", 0x35); /* The next available Counselor/Game Master will respond as soon as possible.
                        * Please check your Journal for messages every few minutes.
                        */

                        PageQueue.Enqueue(new PageEntry(from, $"[Automated: Change Password]<br>Desired password: {pass}<br>Current IP address: {ipAddress}<br>Account IP address: {accessList[0]}", PageType.Account));
                    }
                }
            }
            catch (Exception ex)
            {
                Diagnostics.ExceptionLogging.LogException(ex);
            }
        }

        public static bool CanCreate(IPAddress ip)
        {
            if (!IPTable.TryGetValue(ip, out int value) || IPLimiter.IsExempt(ip))
            {
                return true;
            }

            return value < MaxAccountsPerIP;
        }

        public static void EventSink_AccountLogin(AccountLoginEventArgs e)
        {
            // If the login attempt has already been rejected by another event handler
            // then just return
            if (e.Accepted == false)
                return;

            if (!IPLimiter.SocketBlock && !IPLimiter.Verify(e.State.Address))
            {
                e.Accepted = false;
                e.RejectReason = ALRReason.InUse;

                Utility.PushColor(ConsoleColor.Red);
                Console.WriteLine("Login: {0}: Past IP limit threshold", e.State);
                Utility.PopColor();

                using (StreamWriter op = new StreamWriter("ipLimits.log", true))
                    op.WriteLine("{0}\tPast IP limit threshold\t{1}", e.State, DateTime.UtcNow);

                return;
            }

            //
            // A burst of bad passwords from one address is refused before the
            // hash runs, so the 70 ms cost is paid a handful of times rather
            // than all afternoon. Shared with the web sign in.
            //
            if (LoginThrottle.IsLocked(e.State.Address?.ToString(), out TimeSpan cooldown))
            {
                e.Accepted = false;
                e.RejectReason = ALRReason.BadPass;

                Utility.PushColor(ConsoleColor.Red);
                Console.WriteLine(
                    "Login: {0}: Too many failed sign-ins; refused for {1:0} more minutes",
                    e.State,
                    Math.Ceiling(cooldown.TotalMinutes));
                Utility.PopColor();

                AccountAttackLimiter.RegisterInvalidAccess(e.State);
                return;
            }

            string un = e.Username;
            string pw = e.Password;

            e.Accepted = false;
            Account acct = Accounts.GetAccount(un) as Account;

            if (acct == null)
            {
                if (AutoAccountCreation && un.Trim().Length > 0) // To prevent someone from making an account of just '' or a bunch of meaningless spaces
                {
                    e.State.Account = acct = CreateAccount(e.State, un, pw);
                    e.Accepted = acct == null ? false : acct.CheckAccess(e.State);

                    if (!e.Accepted)
                        e.RejectReason = ALRReason.BadComm;
                }
                else
                {
                    Utility.PushColor(ConsoleColor.Red);
                    Console.WriteLine("Login: {0}: Invalid username '{1}'", e.State, un);
                    Utility.PopColor();
                    e.RejectReason = ALRReason.Invalid;
                }
            }
            else if (!acct.HasAccess(e.State))
            {
                Utility.PushColor(ConsoleColor.Red);
                Console.WriteLine("Login: {0}: Access denied for '{1}'", e.State, un);
                Utility.PopColor();
                e.RejectReason = m_LockdownLevel > AccessLevel.VIP ? ALRReason.BadComm : ALRReason.BadPass;
            }
            else if (!acct.CheckPassword(pw))
            {
                Utility.PushColor(ConsoleColor.Red);
                Console.WriteLine("Login: {0}: Invalid password for '{1}'", e.State, un);
                Utility.PopColor();
                e.RejectReason = ALRReason.BadPass;

                LoginThrottle.RecordFailure(e.State.Address?.ToString());
            }
            else if (acct.Banned)
            {
                Utility.PushColor(ConsoleColor.Red);
                Console.WriteLine("Login: {0}: Banned account '{1}'", e.State, un);
                Utility.PopColor();
                e.RejectReason = ALRReason.Blocked;
            }
            else
            {
                Utility.PushColor(ConsoleColor.Green);
                Console.WriteLine("Login: {0}: Valid credentials for '{1}'", e.State, un);
                Console.WriteLine("Client Type: {0}: {1}", e.State, e.State.IsEnhancedClient ? "Enhanced Client" : "Classic Client");
                Utility.PopColor();
                e.State.Account = acct;
                e.Accepted = true;

                LoginThrottle.RecordSuccess(e.State.Address?.ToString());

                acct.LogAccess(e.State);
            }

            if (!e.Accepted)
                AccountAttackLimiter.RegisterInvalidAccess(e.State);
        }

        public static bool TryGameLogin(NetState state, string userName, string pw)
        {
            if (!IPLimiter.SocketBlock && !IPLimiter.Verify(state.Address))
            {
                Utility.PushColor(ConsoleColor.Red);
                Console.WriteLine("Login: {0}: Past IP limit threshold", state);
                Utility.PopColor();

                using (StreamWriter op = new StreamWriter("ipLimits.log", true))
                {
                    op.WriteLine("{0}\tPast IP limit threshold\t{1}", state, DateTime.UtcNow);
                }

                AccountAttackLimiter.RegisterInvalidAccess(state);
                return false;
            }

            if (LoginThrottle.IsLocked(state.Address?.ToString(), out TimeSpan cooldown))
            {
                Utility.PushColor(ConsoleColor.Red);
                Console.WriteLine(
                    "Login: {0}: Too many failed sign-ins; refused for {1:0} more minutes",
                    state,
                    Math.Ceiling(cooldown.TotalMinutes));
                Utility.PopColor();

                AccountAttackLimiter.RegisterInvalidAccess(state);
                return false;
            }

            Account acct = Accounts.GetAccount(userName) as Account;

            if (acct == null)
            {
                AccountAttackLimiter.RegisterInvalidAccess(state);
                return false;
            }

            if (!acct.HasAccess(state))
            {
                Utility.PushColor(ConsoleColor.Red);
                Console.WriteLine("Login: {0}: Access denied for '{1}'", state, userName);
                Utility.PopColor();

                AccountAttackLimiter.RegisterInvalidAccess(state);
                return false;
            }

            if (!acct.CheckPassword(pw))
            {
                Utility.PushColor(ConsoleColor.Red);
                Console.WriteLine("Login: {0}: Invalid password for '{1}'", state, userName);
                Utility.PopColor();

                LoginThrottle.RecordFailure(state.Address?.ToString());

                AccountAttackLimiter.RegisterInvalidAccess(state);
                return false;
            }

            if (acct.Banned)
            {
                Utility.PushColor(ConsoleColor.Red);
                Console.WriteLine("Login: {0}: Banned account '{1}'", state, userName);
                Utility.PopColor();

                AccountAttackLimiter.RegisterInvalidAccess(state);
                return false;
            }

            LoginThrottle.RecordSuccess(state.Address?.ToString());

            acct.LogAccess(state);

            Utility.PushColor(ConsoleColor.Yellow);
            Console.WriteLine("Login: {0}: Account '{1}' at character list", state, userName);
            Utility.PopColor();

            state.Account = acct;

            if (Siege.SiegeShard)
            {
                state.CityInfo = SiegeStartingCities;
            }
            else
            {
                state.CityInfo = StartingCities;
            }

            return true;
        }

        public static bool CheckAccount(Mobile mobCheck, Mobile accCheck)
        {
            if (accCheck != null && accCheck.Account is Account a)
            {
                for (int i = 0; i < a.Length; ++i)
                {
                    if (a[i] == mobCheck)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public static void DeleteCharacterRequest(NetState state, int index)
        {
            Account acct = state.Account as Account;

            if (acct == null)
            {
                state.Dispose();
            }
            else if (index < 0 || index >= acct.Length)
            {
                state.Send(new CharacterDeleteResultPacket(DeleteResultType.BadRequest));
                state.Send(new CharacterListUpdatePacket(acct));
            }
            else
            {
                Mobile m = acct[index];

                if (m == null)
                {
                    state.Send(new CharacterDeleteResultPacket(DeleteResultType.CharNotExist));
                    state.Send(new CharacterListUpdatePacket(acct));
                }
                else if (m.NetState != null)
                {
                    state.Send(new CharacterDeleteResultPacket(DeleteResultType.CharBeingPlayed));
                    state.Send(new CharacterListUpdatePacket(acct));
                }
                else if (RestrictDeletion && DateTime.UtcNow < m.CreationTime + DeleteDelay)
                {
                    state.Send(new CharacterDeleteResultPacket(DeleteResultType.CharTooYoung));
                    state.Send(new CharacterListUpdatePacket(acct));
                }
                else if (m.IsPlayer() && Region.Find(m.LogoutLocation, m.LogoutMap).GetRegion(typeof(Jail)) != null)	//Don't need to check current location, if netstate is null, they're logged out
                {
                    state.Send(new CharacterDeleteResultPacket(DeleteResultType.BadRequest));
                    state.Send(new CharacterListUpdatePacket(acct));
                }
                else
                {
                    Utility.PushColor(ConsoleColor.Red);
                    Console.WriteLine("Client: {0}: Deleting character {1} (0x{2:X})", state, index, m.Serial.Value);
                    Utility.PopColor();

                    acct.Comments.Add(new AccountComment("System", $"Character #{index + 1} {m} deleted by {state}"));

                    m.Delete();
                    state.Send(new CharacterListUpdatePacket(acct));
                }
            }
        }

        private static bool IsForbiddenChar(char c)
        {
            for (int i = 0; i < m_ForbiddenChars.Length; ++i)
                if (c == m_ForbiddenChars[i])
                    return true;

            return false;
        }

        //
        // Creates an account from the WebUX registration form. It runs on the
        // game thread, like the game login, and applies the same name, password
        // and per-address limits as CreateAccount so a web account cannot
        // bypass them.
        //
        public static Account RegisterAccount(string username, string password, IPAddress address, out string error)
        {
            error = null;

            if (String.IsNullOrEmpty(username))
            {
                error = "Account name is required.";
                return null;
            }

            if (String.IsNullOrEmpty(password))
            {
                error = "Password is required.";
                return null;
            }

            if (!IsPasswordLongEnough(password, out string passwordMessage))
            {
                error = passwordMessage;
                return null;
            }

            if (!IsPasswordDifferentFromName(username, password, out string nameMessage))
            {
                error = nameMessage;
                return null;
            }

            bool isSafe = !(username.StartsWith(" ") || username.EndsWith(" ") || username.EndsWith("."));

            for (int i = 0; isSafe && i < username.Length; ++i)
            {
                isSafe = username[i] >= 0x20 && username[i] < 0x7F && !IsForbiddenChar(username[i]);
            }

            for (int i = 0; isSafe && i < password.Length; ++i)
            {
                isSafe = password[i] >= 0x20 && password[i] < 0x7F;
            }

            if (!isSafe)
            {
                error = "That is not a valid account name or password.";
                return null;
            }

            if (Accounts.GetAccount(username) != null)
            {
                error = "That account name is already in use.";
                return null;
            }

            if (address != null && !CanCreate(address))
            {
                error = "This address cannot create another account.";
                return null;
            }

            Account account = new Account(username, password);

            if (address != null)
            {
                account.LogAccess(address);
            }

            return account;
        }

        private static Account CreateAccount(NetState state, string un, string pw)
        {
            if (un.Length == 0 || pw.Length == 0)
                return null;

            if (!IsPasswordLongEnough(pw, out string passwordMessage))
            {
                Utility.PushColor(ConsoleColor.Red);
                Console.WriteLine(
                    $"Login: {state}: Account '{un}' not created, {passwordMessage}");
                Utility.PopColor();
                return null;
            }

            if (!IsPasswordDifferentFromName(un, pw, out string nameMessage))
            {
                Utility.PushColor(ConsoleColor.Red);
                Console.WriteLine(
                    $"Login: {state}: Account '{un}' not created, {nameMessage}");
                Utility.PopColor();
                return null;
            }

            bool isSafe = !(un.StartsWith(" ") || un.EndsWith(" ") || un.EndsWith("."));

            for (int i = 0; isSafe && i < un.Length; ++i)
                isSafe = un[i] >= 0x20 && un[i] < 0x7F && !IsForbiddenChar(un[i]);

            for (int i = 0; isSafe && i < pw.Length; ++i)
                isSafe = pw[i] >= 0x20 && pw[i] < 0x7F;

            if (!isSafe)
                return null;

            if (!CanCreate(state.Address))
            {
                Utility.PushColor(ConsoleColor.DarkYellow);
                Console.WriteLine("Login: {0}: Account '{1}' not created, ip already has {2} account{3}.", state, un, MaxAccountsPerIP, MaxAccountsPerIP == 1 ? "" : "s");
                Utility.PopColor();
                return null;
            }

            Utility.PushColor(ConsoleColor.Green);
            Console.WriteLine("Login: {0}: Creating new account '{1}'", state, un);
            Utility.PopColor();

            Account a = new Account(un, pw);

            return a;
        }
    }
}
