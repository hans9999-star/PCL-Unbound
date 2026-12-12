using System;
using System.Collections.Generic;
using System.Management;
using PCL.Core.Logging;

namespace PCL.Core.Utils.OS;

public static class HardwareInfo
{
    private static readonly object _Lock = new();
    
    /// <summary>
    /// 系统 CPU 信息
    /// </summary>
    public static string CPUName = "Unknown";

    /// <summary>
    /// 系统 GPU 信息
    /// </summary>
    public static IReadOnlyList<GPUInfo> GPUs { get; private set; } = [];

    /// <summary>
    /// 已安装物理内存大小，单位 MiB
    /// </summary>
    public static long SystemMemorySize = (long)KernelInterop.GetPhysicalMemoryBytes().Total / 1024 / 1024;

    /// <summary>
    ///     当前显示器刷新率（Hz）。0 表示检测不到。<br/>
    ///     分支说明：取自 Win32_VideoController.CurrentRefreshRate —— 虚拟显示器驱动
    ///     （远程控制软件装的 IDD 适配器）该字段为空，所以取有值的最大值即可，
    ///     不会把虚拟设备的假刷新率算进来。多显示器时取最高的那个。
    /// </summary>
    public static int RefreshRate { get; private set; }

    public readonly record struct GPUInfo(string Name, string DriverVersion, long Memory, int RefreshRate);

    /// <summary>
    /// 获取系统信息，例如 CPU 与 GPU，并存储到 CPUName 和 GPUs
    /// </summary>
    public static void GetHardwareInfo()
    {
        // CPU
        var cpuName = (string?)null;
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\CIMV2", "SELECT * FROM Win32_Processor");
            foreach (ManagementObject queryObj in searcher.Get())
            {
                cpuName = queryObj["Name"]?.ToString()?.Trim();
                break;
            }
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "获取 CPU 信息时出错");
        }

        // GPU
        var gpuList = new List<GPUInfo>();
        try
        {
            using var searcher =
                new ManagementObjectSearcher(@"root\CIMV2", "SELECT * FROM Win32_VideoController");
            foreach (ManagementObject queryObj in searcher.Get())
            {
                var gpuInfo = new GPUInfo
                {
                    Name = queryObj["Name"]?.ToString() ?? "",
                    DriverVersion = queryObj["DriverVersion"]?.ToString() ?? "",
                    Memory = queryObj["AdapterRAM"] is not null and not DBNull
                        ? Convert.ToInt64(queryObj["AdapterRAM"]) / (1024 * 1024)
                        : 0,
                    // 刷新率：虚拟显示器该字段为空，真实显卡才有值
                    RefreshRate = queryObj["CurrentRefreshRate"] is not null and not DBNull
                        ? Convert.ToInt32(queryObj["CurrentRefreshRate"])
                        : 0
                };
                gpuList.Add(gpuInfo);
            }
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "获取 GPU 信息时出错");
        }

        // 刷新率取所有**有值**的显卡里最高的那个：
        // 虚拟显示器驱动返回 0，天然被排除；多显示器时取最高值比较保守，
        // 宁可按高刷给建议，也好过按低刷把帧率上限压得过低。
        var refreshRate = 0;
        foreach (var gpu in gpuList)
        {
            if (gpu.RefreshRate > refreshRate) refreshRate = gpu.RefreshRate;
        }

        lock (_Lock)
        {
            if (cpuName is not null)
                CPUName = cpuName;
            if (gpuList.Count > 0)
                GPUs = gpuList;
            RefreshRate = refreshRate;
        }
        LogWrapper.Info($"已获取系统硬件信息（刷新率 {refreshRate} Hz）");
    }
}