// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

using Server.Accounting;
using Server.Misc;

using Xunit;

namespace Server.Tests
{
    //
    // The password tests drive the public API only: SetPassword is reached
    // through the constructor, CheckPassword is the same call the game login
    // and WebAuthApi make, and the stored fields are public properties.
    //
    // The configured mode must stay set for the whole body, including the
    // CheckPassword calls: CheckPassword rewrites an account whose stored mode
    // is not the configured one, in either direction.
    //
    public class AccountPasswordTests
    {
        private static void As(PasswordProtection mode, Action body)
        {
            PasswordProtection previous = AccountHandler.ProtectPasswords;

            AccountHandler.ProtectPasswords = mode;

            try
            {
                body();
            }
            finally
            {
                AccountHandler.ProtectPasswords = previous;
            }
        }

        private static string NewName(string prefix) =>
            prefix + Guid.NewGuid().ToString("N");

        [Fact]
        public void Pbkdf2AcceptsThePasswordAndRejectsAnother()
        {
            string password = "correct horse";

            As(
                PasswordProtection.Pbkdf2,
                () =>
                {
                    var account = new Account(NewName("pbkdf2"), password);

                    Assert.True(account.CheckPassword(password));
                    Assert.False(account.CheckPassword("Correct horse"));
                    Assert.False(account.CheckPassword("correct horse "));

                    Assert.Null(account.PlainPassword);
                    Assert.Null(account._MD5Password);
                    Assert.Null(account._SHA1Password);
                    Assert.Null(account._SHA512Password);

                    Assert.NotNull(account._Pbkdf2Password);

                    // The record carries its own parameters:
                    // pbkdf2-sha256$<iterations>$<salt>$<hash>
                    string[] parts = account._Pbkdf2Password.Split('$');

                    Assert.Equal(4, parts.Length);
                    Assert.Equal("pbkdf2-sha256", parts[0]);
                    Assert.Equal("210000", parts[1]);
                });
        }

        [Fact]
        public void PasswordPolicyRequiresEightCharacters()
        {
            Assert.False(AccountHandler.IsPasswordLongEnough(null, out string message));
            Assert.NotEmpty(message);

            Assert.False(AccountHandler.IsPasswordLongEnough("1234567", out message));
            Assert.NotEmpty(message);

            Assert.True(AccountHandler.IsPasswordLongEnough("12345678", out message));
            Assert.Null(message);
        }

        [Fact]
        public void NewPasswordMustDifferFromTheAccountName()
        {
            Assert.False(AccountHandler.IsPasswordDifferentFromName("Buffy", "buffy", out string message));
            Assert.NotEmpty(message);

            Assert.True(AccountHandler.IsPasswordDifferentFromName("Buffy", "buffy123", out message));
            Assert.Null(message);

            Assert.True(AccountHandler.IsPasswordDifferentFromName(null, "anything", out message));

            string name = NewName("same");

            Assert.Null(AccountHandler.RegisterAccount(
                name,
                name.ToLowerInvariant(),
                null,
                out string error));
            Assert.Contains("account name", error);
            Assert.Null(Accounts.GetAccount(name));
        }

        [Fact]
        public void RegistrationCreatesAnAccountWithTheGivenPassword()
        {
            string name = NewName("register");

            As(
                PasswordProtection.Pbkdf2,
                () =>
                {
                    Account account = AccountHandler.RegisterAccount(
                        name,
                        "longenough",
                        null,
                        out string error);

                    try
                    {
                        Assert.Null(error);
                        Assert.NotNull(account);
                        Assert.Equal(name, account.Username);
                        Assert.Equal(AccessLevel.Player, account.AccessLevel);
                        Assert.True(account.CheckPassword("longenough"));
                        Assert.NotNull(Accounts.GetAccount(name));
                    }
                    finally
                    {
                        account?.Delete();
                    }

                    Assert.Null(Accounts.GetAccount(name));
                });
        }

        [Fact]
        public void RegistrationAppliesTheNameAndPasswordRules()
        {
            Assert.Null(AccountHandler.RegisterAccount("", "longenough", null, out string error));
            Assert.NotEmpty(error);

            Assert.Null(AccountHandler.RegisterAccount("bad name", "longenough", null, out error));
            Assert.NotEmpty(error);

            Assert.Null(AccountHandler.RegisterAccount("bad.", "longenough", null, out error));
            Assert.NotEmpty(error);

            Assert.Null(AccountHandler.RegisterAccount("goodname", "short", null, out error));
            Assert.NotEmpty(error);
        }

        [Fact]
        public void Pbkdf2ReadsOnlyTheFirst256Characters()
        {
            string longPassword = new string('a', 260) + "tail";

            As(
                PasswordProtection.Pbkdf2,
                () =>
                {
                    var account = new Account(NewName("long"), longPassword);

                    // The stored hash was made from the first 256 characters,
                    // so a shorter prefix of 'a' still verifies.
                    Assert.True(account.CheckPassword(new string('a', 256)));

                    // Everything past the 256th character is ignored, so the
                    // tail of the real password does not matter either.
                    Assert.True(account.CheckPassword(new string('a', 270)));

                    // A different character inside the first 256 must fail.
                    Assert.False(account.CheckPassword(new string('a', 255) + "b"));
                });
        }

        [Fact]
        public void Sha1RecordIsRewrittenAsPbkdf2OnSignIn()
        {
            string password = "hunter2";

            Account account = null;

            As(
                PasswordProtection.NewCrypt,
                () => account = new Account(NewName("migrate"), password));

            // An account written under the old mode holds a SHA-1 value.
            Assert.NotNull(account._SHA1Password);
            Assert.Null(account._Pbkdf2Password);

            As(
                PasswordProtection.Pbkdf2,
                () =>
                {
                    // The old value still verifies, and the sign in rewrites it.
                    Assert.True(account.CheckPassword(password));

                    Assert.Null(account._SHA1Password);
                    Assert.NotNull(account._Pbkdf2Password);
                    Assert.StartsWith("pbkdf2-sha256$", account._Pbkdf2Password);

                    // The rewritten record still answers for the same password,
                    // and a wrong one does not.
                    Assert.True(account.CheckPassword(password));
                    Assert.False(account.CheckPassword("hunter3"));
                });
        }
    }
}
