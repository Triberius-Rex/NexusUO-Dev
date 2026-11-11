using System;
using Server.Accounting;

namespace Server.Crucible.Kestrel
{
    public interface IKestrelSession
    {
        Guid SessionId { get; }

        string AccountName { get; }

        AccessLevel AccessLevel { get; }

        DateTime CreatedUtc { get; }

        DateTime ExpiresUtc { get; }

        bool IsExpired { get; }

        string RemoteAddress { get; }
    }
}
