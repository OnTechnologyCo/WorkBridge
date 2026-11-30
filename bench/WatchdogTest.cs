using System;

namespace WorkBridge
{
    internal static class WatchdogTest
    {
        private static int passed;
        private static void Check(bool ok, string label)
        {
            if (!ok) throw new Exception("FAIL: " + label);
            passed++;
            Console.WriteLine("PASS " + label);
        }

        public static int Main(string[] args)
        {
            try
            {
                DateTime start = new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc);

                // 1. Agent hang watchdog checks
                Check(!AgentWatchdogPolicy.IsAgentHung(start, start.AddSeconds(10), 1234, null),
                    "within startup grace period null status is not treated as hung");
                Check(AgentWatchdogPolicy.IsAgentHung(start, start.AddSeconds(26), 1234, null),
                    "after startup grace period missing status triggers restart");
                Check(AgentWatchdogPolicy.IsAgentHung(start, start.AddSeconds(40), 1234,
                    new AgentStatus { Pid = 9999, UtcTime = start.AddSeconds(39) }),
                    "status belonging to different PID triggers restart");
                Check(!AgentWatchdogPolicy.IsAgentHung(start, start.AddSeconds(60), 1234,
                    new AgentStatus { Pid = 1234, UtcTime = start.AddSeconds(58) }),
                    "fresh heartbeat with matching PID stays healthy");
                Check(!AgentWatchdogPolicy.IsAgentHung(start, start.AddSeconds(60), 1234,
                    new AgentStatus { Pid = 1234, UtcTime = start.AddSeconds(30) }),
                    "exact 30s heartbeat boundary stays healthy");
                Check(AgentWatchdogPolicy.IsAgentHung(start, start.AddSeconds(61), 1234,
                    new AgentStatus { Pid = 1234, UtcTime = start.AddSeconds(30) }),
                    "heartbeat older than 30s is detected as hung");

                // 2. Rapid crash backoff checks
                Check(AgentWatchdogPolicy.RestartDelayMs(0) == 0, "zero rapid crashes restarts immediately");
                Check(AgentWatchdogPolicy.RestartDelayMs(1) == 0, "first unexpected exit restarts immediately");
                Check(AgentWatchdogPolicy.RestartDelayMs(2) == 1000, "second rapid crash backs off 1s");
                Check(AgentWatchdogPolicy.RestartDelayMs(3) == 2000, "third rapid crash backs off 2s");
                Check(AgentWatchdogPolicy.RestartDelayMs(4) == 5000, "fourth rapid crash backs off 5s");
                Check(AgentWatchdogPolicy.RestartDelayMs(10) == 10000, "backoff capped at 10s");

                // 3. Tray visibility & shortcut-only mode checks
                Check(!TrayPolicy.IsHidden(""), "default empty hide_tray is visible");
                Check(!TrayPolicy.IsHidden("0"), "hide_tray=0 is visible");
                Check(TrayPolicy.IsHidden("1"), "hide_tray=1 is hidden");

                Check(TrayPolicy.ShouldShowTrayIcon(false, true, "0"), "normal service mode shows tray icon by default");
                Check(!TrayPolicy.ShouldShowTrayIcon(false, true, "1"), "service mode hides tray icon when hide_tray=1");
                Check(TrayPolicy.ShouldShowTrayIcon(false, false, "1"), "standalone mode retains tray icon even when hide_tray=1");
                Check(!TrayPolicy.ShouldShowTrayIcon(true, true, "0"), "admin window suppresses duplicate tray icon in service mode");

                Check(!TrayPolicy.ShouldExitOnClose(false, true, "0"), "default service mode minimizes UI to tray on close");
                Check(TrayPolicy.ShouldExitOnClose(false, true, "1"), "hide_tray=1 in service mode exits UI cleanly on close");
                Check(!TrayPolicy.ShouldExitOnClose(false, false, "1"), "standalone mode does not drop server on close");
                Check(TrayPolicy.ShouldExitOnClose(true, true, "0"), "admin window exits cleanly on close");

                Check(!TrayPolicy.ShouldSkipAutoTrayLaunch("--tray", true, "0"), "default --tray launches normally");
                Check(TrayPolicy.ShouldSkipAutoTrayLaunch("--tray", true, "1"), "hide_tray=1 skips --tray auto-launch when service runs");
                Check(!TrayPolicy.ShouldSkipAutoTrayLaunch("", true, "1"), "manual shortcut launch still opens window when hide_tray=1");
                Check(!TrayPolicy.ShouldSkipAutoTrayLaunch("--tray", false, "1"), "non-service mode does not skip --tray launch");

                Console.WriteLine("ALL " + passed + " WATCHDOG & TRAY POLICY CHECKS PASSED");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
        }
    }
}
