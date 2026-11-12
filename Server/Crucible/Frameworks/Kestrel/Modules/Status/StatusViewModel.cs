namespace Server.Crucible.Frameworks.Kestrel.Pages.Status
{
    public sealed class StatusViewModel
    {
        public string ShardName { get; set; }

        public int OnlinePlayers { get; set; }

        public string Uptime { get; set; }

        public string StartTime { get; set; }

        public string Version { get; set; }
    }
}
