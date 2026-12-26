using System;
using System.Runtime.InteropServices;

namespace ScreenAssistant
{
    internal sealed class DeviceProfile
    {
        internal static readonly DeviceProfile Current = Detect();

        internal readonly int GpuTier;
        internal readonly int CpuCores;
        internal readonly long TotalRamMb;

        private readonly object batteryGate = new object();
        private DateTime lastBatteryCheckUtc = DateTime.MinValue;
        private bool cachedOnBattery;

        private DeviceProfile(int gpuTier, int cpuCores, long totalRamMb)
        {
            GpuTier = gpuTier;
            CpuCores = cpuCores;
            TotalRamMb = totalRamMb;
        }

        private static DeviceProfile Detect()
        {
            int gpuTier = 2;
            try
            {
                gpuTier = System.Windows.Media.RenderCapability.Tier >> 16;
            }
            catch
            {
                gpuTier = 2;
            }

            int cpuCores = Math.Max(1, Environment.ProcessorCount);
            long totalRamMb = 8192;
            try
            {
                MEMORYSTATUSEX status = new MEMORYSTATUSEX();
                status.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (GlobalMemoryStatusEx(ref status) && status.ullTotalPhys > 0)
                {
                    totalRamMb = (long)(status.ullTotalPhys / (1024UL * 1024UL));
                }
            }
            catch
            {
                totalRamMb = 8192;
            }

            return new DeviceProfile(gpuTier, cpuCores, totalRamMb);
        }

        internal bool IsOnBattery()
        {
            DateTime now = DateTime.UtcNow;
            lock (batteryGate)
            {
                if ((now - lastBatteryCheckUtc).TotalSeconds < 15.0)
                    return cachedOnBattery;
                lastBatteryCheckUtc = now;
                try
                {
                    SYSTEM_POWER_STATUS sps;
                    if (GetSystemPowerStatus(out sps))
                        cachedOnBattery = (sps.ACLineStatus == 0);
                    else
                        cachedOnBattery = false;
                }
                catch
                {
                    cachedOnBattery = false;
                }
                return cachedOnBattery;
            }
        }

        internal static bool ShouldUseHardwareEffects(int gpuTier)
        {
            return gpuTier >= 1;
        }

        internal static double ComputeBackdropBlurRadius(int gpuTier, bool onBattery)
        {
            if (gpuTier <= 0) return 0.0;
            if (gpuTier == 1 || onBattery) return 16.0;
            return 24.0;
        }

        internal static int ComputeBackdropDownsample(int gpuTier)
        {
            return gpuTier <= 0 ? 4 : 2;
        }

        internal static void ComputeBackdropPollIntervals(int gpuTier, bool onBattery, out int activeMs, out int idleMs)
        {
            if (gpuTier <= 0)
            {
                activeMs = 600;
                idleMs = 1800;
                return;
            }
            if (gpuTier == 1 || onBattery)
            {
                activeMs = 480;
                idleMs = 1400;
                return;
            }
            activeMs = 320;
            idleMs = 900;
        }

        internal static void ComputeScreenStreamIntervals(int cpuCores, bool onBattery, out int activeMs, out int idleMs)
        {
            if (cpuCores <= 4 || onBattery)
            {
                activeMs = 500;
                idleMs = 1700;
                return;
            }
            activeMs = 350;
            idleMs = 1100;
        }

        internal static int ComputeOptimalWhisperThreads(int cpuCores, bool usingVulkan)
        {
            int cores = Math.Max(1, cpuCores);
            if (usingVulkan)
            {
                if (cores == 1) return 1;
                return Math.Max(2, Math.Min(4, cores / 2));
            }
            if (cores <= 2) return 1;
            if (cores <= 4) return cores - 1;
            return Math.Min(8, cores - 2);
        }

        internal static void ComputeUiTreeBudget(int cpuCores, bool onBattery, out int budgetMs, out int maxNodes)
        {
            if (cpuCores <= 4 || onBattery)
            {
                budgetMs = 85;
                maxNodes = 140;
                return;
            }
            budgetMs = 120;
            maxNodes = 220;
        }

        internal static string ResolveCpuFallbackModelPref(string requestedPref, int cpuCores, long totalRamMb)
        {
            string p = (requestedPref ?? "turbo").Trim().ToLowerInvariant();
            if (p == "turbo" || p == "local_turbo")
            {
                if (cpuCores <= 2 || totalRamMb < 4096) return "base";
                if (cpuCores <= 4 || totalRamMb < 6144) return "small";
            }
            return requestedPref;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            internal uint dwLength;
            internal uint dwMemoryLoad;
            internal ulong ullTotalPhys;
            internal ulong ullAvailPhys;
            internal ulong ullTotalPageFile;
            internal ulong ullAvailPageFile;
            internal ulong ullTotalVirtual;
            internal ulong ullAvailVirtual;
            internal ulong ullAvailExtendedVirtual;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEM_POWER_STATUS
        {
            internal byte ACLineStatus;
            internal byte BatteryFlag;
            internal byte BatteryLifePercent;
            internal byte SystemStatusFlag;
            internal uint BatteryLifeTime;
            internal uint BatteryFullLifeTime;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [DllImport("kernel32.dll")]
        private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);
    }
}
