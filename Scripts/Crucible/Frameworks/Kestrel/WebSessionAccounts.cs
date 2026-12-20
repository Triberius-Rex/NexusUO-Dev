// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using Server.Accounting;
using Server.Crucible.Kestrel;

//
// Not .Kestrel.Accounts: a namespace called Accounts under Kestrel shadows
// Server.Accounting.Accounts in every sibling namespace, and WebAuthApi stops
// compiling.
//
namespace Server.Crucible.Frameworks.Kestrel.Sessions
{
    //
    // The account lookup a restored web session uses.
    //
    // The account table lives here in Scripts, and KestrelHost lives in Server,
    // which cannot reference this assembly. WebSessions therefore asks through
    // a delegate, and this class registers it at start up. The rank comes from
    // the account itself, so a demotion or a deleted account ends the session at
    // the next start instead of outliving it.
    //
    public static class WebSessionAccounts
    {
        public static void Initialize()
        {
            WebSessions.AccountResolver = Resolve;
        }

        private static SessionAccount Resolve(string username)
        {
            IAccount account = Accounts.GetAccount(username);

            if (account == null || account.Banned)
            {
                return null;
            }

            return new SessionAccount
            {
                Username = account.Username,
                AccessLevel = account.AccessLevel
            };
        }
    }
}
