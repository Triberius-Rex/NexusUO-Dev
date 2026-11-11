namespace Server.Crucible.Frameworks.Kestrel.Pages.Status
{
    public sealed class StatusViewModel
    {
        public int OnlinePlayers { get; set; }

        public int AccountsOnline { get; set; }

        public string Uptime { get; set; }

        public string StartTime { get; set; }

        public int Mobiles { get; set; }

        public int Items { get; set; }

        public int SpawnDefinitions { get; set; }

        public string Version { get; set; }
    }
}
