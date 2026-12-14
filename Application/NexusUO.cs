using Server;

namespace NexusUO
{
	public static class NexusUO
	{
		static void Main(string[] args)
		{
			//
			// One shard per folder. The lock is taken before the configuration is
			// read, so a second process stops before it touches Saves/ and says
			// which process holds the folder.
			//
			using (WorldLock guard = WorldLock.Acquire())
			{
				if (guard == null)
				{
					return;
				}

				Core.Setup(args);
				Core.Run();
			}
		}
	}
}
