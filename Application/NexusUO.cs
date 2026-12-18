using System.Reflection;
using Server;

namespace NexusUO
{
	public static class NexusUO
	{
		static void Main(string[] args)
		{
			//
			// Core.BaseDirectory reads the entry assembly's location and caches
			// the result. Assign the assembly before the lock, because Acquire
			// asks for the directory and an unset Assembly would cache an empty
			// base directory and leave session storage disabled for the run.
			//
			Core.Assembly = Assembly.GetEntryAssembly();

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
