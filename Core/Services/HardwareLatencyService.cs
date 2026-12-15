using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;
using HeroTweaker.Core.Models;
using HeroTweaker.Core.Models.Transactions;

namespace HeroTweaker.Core.Services;

/// <summary>
/// Narrow, opt-in hardware interrupt experiments. No device is changed during discovery.
/// </summary>
public static class HardwareLatencyService
{
    private const string UsbClassGuid = "{36fc9e60-c465-11cf-8056-444553540000}";
    private const string UsbXhciService = "USBXHCI";
    private const string DevicePriorityValue = "DevicePriority";
    private const int HighInterruptPriority = 3;

    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfAllClasses = 0x00000004;
    private const uint SpdrpDeviceDesc = 0x00000000;
    private const uint SpdrpHardwareId = 0x00000001;
    private const uint SpdrpService = 0x00000004;
    private const uint SpdrpClass = 0x00000007;
    private const uint SpdrpFriendlyName = 0x0000000C;

    private const int CrSuccess = 0;
    private const int ErrorInsufficientBuffer = 122;

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInfoData
    {
        public uint CbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SetupDiGetClassDevsW(IntPtr classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SpDeviceInfoData deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr deviceInfoSet, ref SpDeviceInfoData deviceInfoData,
        uint property, out uint propertyRegDataType, IntPtr propertyBuffer, uint propertyBufferSize, out uint requiredSize);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInstanceIdW(IntPtr deviceInfoSet, ref SpDeviceInfoData deviceInfoData,
        StringBuilder deviceInstanceId, int deviceInstanceIdSize, out int requiredSize);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint parentDevInst, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_IDW(uint devInst, StringBuilder buffer, int bufferLength, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputDeviceList(IntPtr deviceList, ref uint numberOfDevices, uint structureSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetRawInputDeviceInfoW(IntPtr device, uint command, StringBuilder? data, ref uint size);

    private static readonly IntPtr InvalidHandle = new(-1);

    private sealed record PnpNode(string InstanceId, string ClassName, string Service, string Name, string HardwareId, uint DevInst);

    public static Task<IReadOnlyList<ExperimentalMouseControllerModel>> GetUsbMouseControllerPairsAsync() =>
        Task.Run(GetUsbMouseControllerPairs);

    private static IReadOnlyList<ExperimentalMouseControllerModel> GetUsbMouseControllerPairs()
    {
        var devices = EnumeratePresentPnpNodes();
        var controllerByInstance = devices
            .Where(node => node.ClassName.Equals("USB", StringComparison.OrdinalIgnoreCase) &&
                           node.Service.Equals(UsbXhciService, StringComparison.OrdinalIgnoreCase) &&
                           node.InstanceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(node => node.InstanceId, node => node, StringComparer.OrdinalIgnoreCase);

        if (controllerByInstance.Count == 0) return Array.Empty<ExperimentalMouseControllerModel>();

        var pairs = new Dictionary<string, ExperimentalMouseControllerModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var mouse in devices.Where(node => node.ClassName.Equals("Mouse", StringComparison.OrdinalIgnoreCase)))
        {
            var controller = FindUsbHostController(mouse);
            if (controller == null || !controllerByInstance.TryGetValue(controller, out var pciController)) continue;

            string controllerRegistryPath = GetPciInstanceRegistryPath(pciController.InstanceId);
            string? driverPath;
            int? msiSupported;
            int? devicePriority;
            try
            {
                using var instanceKey = Registry.LocalMachine.OpenSubKey(controllerRegistryPath);
                if (instanceKey == null) continue;
                driverPath = instanceKey.GetValue("Driver") as string;

                using var msiKey = instanceKey.OpenSubKey(@"Device Parameters\Interrupt Management\MessageSignaledInterruptProperties");
                msiSupported = TryReadDword(msiKey, "MSISupported");
                using var priorityKey = instanceKey.OpenSubKey(@"Device Parameters\Interrupt Management\Affinity Policy");
                devicePriority = TryReadDword(priorityKey, DevicePriorityValue);
            }
            catch { continue; }

            string driverName = ReadControllerDriverName(driverPath) ?? pciController.Name;
            string mouseLabel = FormatMouseName(mouse);
            string pairKey = mouse.InstanceId + "|" + pciController.InstanceId;
            pairs[pairKey] = new ExperimentalMouseControllerModel(
                mouse.InstanceId,
                mouseLabel,
                pciController.InstanceId,
                driverName,
                msiSupported,
                devicePriority,
                FindRollbackTransactionId(pciController.InstanceId));
        }

        return pairs.Values.OrderBy(pair => pair.MouseName, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public static async Task<string> SetUsbHostControllerHighPriorityAsync(string controllerInstanceId, string mouseInstanceId)
    {
        return await Task.Run(async () =>
        {
            var pairs = GetUsbMouseControllerPairs();
            var pair = pairs.FirstOrDefault(item =>
                item.ControllerInstanceId.Equals(controllerInstanceId, StringComparison.OrdinalIgnoreCase) &&
                item.MouseInstanceId.Equals(mouseInstanceId, StringComparison.OrdinalIgnoreCase));
            if (pair == null) throw new InvalidOperationException("Мышь больше не найдена на этом USB-контроллере. Обнови список устройств.");
            if (pair.DevicePriority == HighInterruptPriority) throw new InvalidOperationException("Для этого контроллера уже задан высокий приоритет.");

            string registryPath = GetPciInstanceRegistryPath(pair.ControllerInstanceId) +
                @"\Device Parameters\Interrupt Management\Affinity Policy";
            var snapshot = TransactionManager.CreateRegistrySnapshot(RegistryHive.LocalMachine, registryPath, DevicePriorityValue)
                ?? throw new InvalidOperationException("Не удалось сохранить исходное значение реестра.");
            var record = new TransactionRecord
            {
                TweakId = GetTweakId(pair.ControllerInstanceId),
                TweakName = $"Высокий IRQ-приоритет USB-контроллера · {pair.ControllerName}",
                Category = "Экспериментальное",
                IsApplied = true,
                Details = $"DevicePriority: {FormatPriority(pair.DevicePriority)} → High (3). Мышь: {pair.MouseName}. Нужна перезагрузка."
            };
            record.Snapshots.Add(snapshot);

            // Persist the exact pre-change state before writing to HKLM so a failed
            // write or later rollback never loses the original value/type/existence.
            await TransactionManager.CommitTransactionAsync(record);
            try
            {
                using var key = Registry.LocalMachine.CreateSubKey(registryPath, writable: true)
                    ?? throw new InvalidOperationException("Не удалось открыть параметры прерываний USB-контроллера для записи.");
                key.SetValue(DevicePriorityValue, HighInterruptPriority, RegistryValueKind.DWord);
            }
            catch
            {
                await TransactionManager.RollbackTransactionAsync(record.Id);
                throw;
            }

            return record.Id.ToString();
        });
    }

    public static async Task<(bool Success, string Message)> RestoreUsbPriorityAsync(string transactionId)
    {
        if (!Guid.TryParse(transactionId, out var id)) return (false, "Идентификатор отката некорректен.");
        return await TransactionManager.RollbackTransactionAsync(id);
    }

    public static string FormatPriority(int? value) => value switch
    {
        1 => "Низкий",
        2 => "Обычный",
        3 => "Высокий",
        null => "По умолчанию драйвера",
        _ => $"Неизвестное значение ({value})"
    };

    private static string? FindRollbackTransactionId(string controllerInstanceId)
    {
        var record = TransactionManager.GetHistory().FirstOrDefault(item =>
            item.TweakId.Equals(GetTweakId(controllerInstanceId), StringComparison.OrdinalIgnoreCase) &&
            item.IsApplied && !item.IsRolledBack);
        return record?.Id.ToString();
    }

    private static string GetTweakId(string controllerInstanceId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(controllerInstanceId.ToUpperInvariant()));
        return "experimental_usb_irq_" + Convert.ToHexString(hash.AsSpan(0, 10));
    }

    private static IReadOnlyList<PnpNode> EnumeratePresentPnpNodes()
    {
        var nodes = new List<PnpNode>();
        IntPtr set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, DigcfPresent | DigcfAllClasses);
        if (set == InvalidHandle) throw new InvalidOperationException("Windows не вернула список подключённых устройств.");

        try
        {
            for (uint index = 0; ; index++)
            {
                var data = new SpDeviceInfoData { CbSize = (uint)Marshal.SizeOf<SpDeviceInfoData>() };
                if (!SetupDiEnumDeviceInfo(set, index, ref data)) break;

                string instanceId = GetInstanceId(set, ref data);
                if (string.IsNullOrWhiteSpace(instanceId)) continue;
                string className = GetStringProperty(set, ref data, SpdrpClass);
                string service = GetStringProperty(set, ref data, SpdrpService);
                if (!className.Equals("Mouse", StringComparison.OrdinalIgnoreCase) &&
                    !(className.Equals("USB", StringComparison.OrdinalIgnoreCase) && service.Equals(UsbXhciService, StringComparison.OrdinalIgnoreCase)))
                    continue;

                string name = GetStringProperty(set, ref data, SpdrpFriendlyName);
                if (string.IsNullOrWhiteSpace(name)) name = GetStringProperty(set, ref data, SpdrpDeviceDesc);
                string hardwareId = GetStringProperty(set, ref data, SpdrpHardwareId);
                nodes.Add(new PnpNode(instanceId, className, service, name, hardwareId, data.DevInst));
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }

        return nodes;
    }

    private static string? FindUsbHostController(PnpNode node)
    {
        uint current = node.DevInst;
        for (var depth = 0; depth < 16; depth++)
        {
            if (CM_Get_Parent(out var parent, current, 0) != CrSuccess) break;
            current = parent;
            var id = new StringBuilder(512);
            if (CM_Get_Device_IDW(current, id, id.Capacity, 0) != CrSuccess) continue;
            string instanceId = id.ToString();
            if (instanceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase) &&
                TryReadControllerService(instanceId, out var service) &&
                service.Equals(UsbXhciService, StringComparison.OrdinalIgnoreCase))
                return instanceId;
        }
        return null;
    }

    private static bool TryReadControllerService(string instanceId, out string service)
    {
        service = string.Empty;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(GetPciInstanceRegistryPath(instanceId));
            if (key == null || !string.Equals(key.GetValue("ClassGUID") as string, UsbClassGuid, StringComparison.OrdinalIgnoreCase)) return false;
            service = key.GetValue("Service") as string ?? string.Empty;
            return true;
        }
        catch { return false; }
    }

    private static string GetPciInstanceRegistryPath(string instanceId)
    {
        if (!instanceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Ожидался PCI instance ID.", nameof(instanceId));
        var parts = instanceId[4..].Split('\\', 2);
        if (parts.Length != 2) throw new ArgumentException("PCI instance ID имеет неверный формат.", nameof(instanceId));
        return $@"SYSTEM\CurrentControlSet\Enum\PCI\{parts[0]}\{parts[1]}";
    }

    private static int? TryReadDword(RegistryKey? key, string name)
    {
        try { return key?.GetValue(name) is int value ? value : null; }
        catch { return null; }
    }

    private static string? ReadControllerDriverName(string? driverPath)
    {
        if (string.IsNullOrWhiteSpace(driverPath)) return null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Control\Class\{driverPath}");
            return key?.GetValue("DriverDesc") as string;
        }
        catch { return null; }
    }

    private static string FormatMouseName(PnpNode mouse)
    {
        string shortId = mouse.InstanceId.Split('\\').LastOrDefault() ?? string.Empty;
        string suffix = shortId.Length > 10 ? shortId[^8..] : shortId;
        string hardware = mouse.HardwareId.Split('\0', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        string model = hardware.Contains("VID_", StringComparison.OrdinalIgnoreCase)
            ? hardware.Split('&').Where(part => part.StartsWith("VID_", StringComparison.OrdinalIgnoreCase) || part.StartsWith("PID_", StringComparison.OrdinalIgnoreCase)).Take(2).Aggregate((left, right) => left + " " + right)
            : string.Empty;
        return string.Join(" · ", new[] { mouse.Name, model, suffix }.Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    private static string GetInstanceId(IntPtr set, ref SpDeviceInfoData data)
    {
        var probe = new StringBuilder(1);
        SetupDiGetDeviceInstanceIdW(set, ref data, probe, 0, out var required);
        if (required <= 1) return string.Empty;
        var buffer = new StringBuilder(required);
        return SetupDiGetDeviceInstanceIdW(set, ref data, buffer, buffer.Capacity, out _) ? buffer.ToString() : string.Empty;
    }

    private static string GetStringProperty(IntPtr set, ref SpDeviceInfoData data, uint property)
    {
        SetupDiGetDeviceRegistryPropertyW(set, ref data, property, out _, IntPtr.Zero, 0, out var required);
        if (required == 0 || Marshal.GetLastWin32Error() != ErrorInsufficientBuffer) return string.Empty;
        var buffer = Marshal.AllocHGlobal((int)required);
        try
        {
            if (!SetupDiGetDeviceRegistryPropertyW(set, ref data, property, out _, buffer, required, out _)) return string.Empty;
            return Marshal.PtrToStringUni(buffer) ?? string.Empty;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>Legacy timer helper retained for older internal callers.</summary>
    public static async Task ConfigureKernelTimersAsync(bool enableLowLatency, Action<string, LogLevel>? log = null)
    {
        await Task.Run(() =>
        {
            try
            {
                if (enableLowLatency)
                {
                    RunBcdCommand("/set disabledynamictick yes");
                    RunBcdCommand("/set tscsyncpolicy Enhanced");
                    RunBcdCommand("/deletevalue useplatformclock");
                    log?.Invoke("Таймеры ядра изменены. Для проверки эффекта сравни показатели до и после.", LogLevel.Success);
                }
                else
                {
                    RunBcdCommand("/set disabledynamictick no");
                    RunBcdCommand("/deletevalue tscsyncpolicy");
                    log?.Invoke("Параметры таймеров возвращены к стандартной политике Windows.", LogLevel.Info);
                }
            }
            catch (Exception ex) { log?.Invoke($"Ошибка настройки таймеров: {ex.Message}", LogLevel.Error); }
        });
    }

    private static void RunBcdCommand(string args)
    {
        try
        {
            var psi = new ProcessStartInfo { FileName = "bcdedit.exe", Arguments = args, CreateNoWindow = true, UseShellExecute = false };
            using var process = Process.Start(psi);
            process?.WaitForExit(1500);
        }
        catch { }
    }
}
