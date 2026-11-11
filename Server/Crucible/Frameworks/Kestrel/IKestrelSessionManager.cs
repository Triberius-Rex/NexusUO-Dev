using System;
using Server.Accounting;

namespace Server.Crucible.Kestrel
{
    public interface IKestrelSessionManager
    {
        IKestrelSession CreateSession(
            string accountName,
            AccessLevel accessLevel,
            TimeSpan lifetime);

        IKestrelSession GetSession(Guid sessionId);

        bool Validate(Guid sessionId);

        void Revoke(Guid sessionId);

        void CleanupExpiredSessions();
    }
}
