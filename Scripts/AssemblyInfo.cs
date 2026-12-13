using System.Runtime.CompilerServices;

//
// The backup retention rule is internal so the shard's public surface stays
// small; the tests need it to prove that a tiny size cap deletes a copy and
// never a world snapshot, against a scratch folder instead of Saves/.
//
[assembly: InternalsVisibleTo("Server.Tests")]
