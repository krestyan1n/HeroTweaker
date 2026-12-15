using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace HeroTweaker.Installer
{
    public static class PayloadArchive
    {
        public const string PayloadResourceName = "HeroTweaker.Installer.payload.zip";
        public const string MetadataResourceName = "HeroTweaker.Installer.metadata.json";
        public const string UninstallerResourceName = "HeroTweaker.Installer.uninstaller.exe";

        private const long MaxExpandedBytes = 2L * 1024 * 1024 * 1024;
        private const int MaxEntries = 5000;

        public static List<string> ExtractAndValidate(
            InstallerMetadata metadata,
            string stagingDirectory,
            Action<double, string> reportProgress,
            Action<string> log)
        {
            if (metadata == null) throw new InstallException("Отсутствуют метаданные установочного пакета.");
            if (string.IsNullOrWhiteSpace(stagingDirectory)) throw new InstallException("Не задана временная папка распаковки.");

            string stagingRoot = Path.GetFullPath(stagingDirectory);
            string stagingPrefix = stagingRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            Directory.CreateDirectory(stagingRoot);

            using (Stream payloadStream = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResourceName))
            {
                if (payloadStream == null)
                    throw new InstallException("В установщик не встроен payload. Соберите установщик через scripts/Build-Installer.ps1.");
                if (!payloadStream.CanSeek)
                    throw new InstallException("Поток установочного пакета не поддерживает произвольный доступ.");

                string actualHash = ComputeSha256(payloadStream);
                payloadStream.Position = 0;
                log("Проверка SHA-256 установочного пакета...");
                if (string.IsNullOrWhiteSpace(metadata.PayloadSha256))
                    throw new InstallException("В метаданных установщика отсутствует SHA-256 пакета.");
                if (!string.Equals(actualHash, metadata.PayloadSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InstallException("SHA-256 установочного пакета не совпадает с метаданными. Файл установщика повреждён.");
                log("SHA-256 пакета подтверждён: " + actualHash);

                var entries = new List<ZipArchiveEntry>();
                var relativePaths = new List<string>();
                var uniquePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                long expandedBytes = 0;
                bool containsExecutable = false;

                using (var archive = new ZipArchive(payloadStream, ZipArchiveMode.Read, true))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        string normalized = NormalizeEntryName(entry.FullName);
                        if (normalized == null) continue;
                        if (entries.Count >= MaxEntries)
                            throw new InstallException("В установочном пакете слишком много файлов.");
                        if (uniquePaths.Contains(normalized))
                            throw new InstallException("В установочном пакете есть повторяющийся путь: " + normalized);
                        uniquePaths.Add(normalized);

                        int unixFileType = (entry.ExternalAttributes >> 16) & 0xF000;
                        if (unixFileType == 0xA000)
                            throw new InstallException("Установочный пакет содержит символическую ссылку: " + normalized);

                        expandedBytes = checked(expandedBytes + entry.Length);
                        if (expandedBytes > MaxExpandedBytes)
                            throw new InstallException("Распакованный установочный пакет превышает допустимый размер.");

                        if (string.Equals(normalized, metadata.ExecutableNameOrDefault, StringComparison.OrdinalIgnoreCase))
                            containsExecutable = true;

                        entries.Add(entry);
                        relativePaths.Add(normalized.Replace('/', Path.DirectorySeparatorChar));
                    }

                    if (!containsExecutable)
                        throw new InstallException("В корне установочного пакета не найден " + metadata.ExecutableNameOrDefault + ".");
                    if (metadata.FileCount > 0 && entries.Count != metadata.FileCount)
                        throw new InstallException("Количество файлов в пакете не совпадает с метаданными установщика.");

                    log("Распаковка файлов: " + entries.Count + ", " + FormatBytes(expandedBytes));
                    for (int index = 0; index < entries.Count; index++)
                    {
                        ZipArchiveEntry entry = entries[index];
                        string normalized = NormalizeEntryName(entry.FullName);
                        string destination = Path.GetFullPath(Path.Combine(stagingRoot, normalized.Replace('/', Path.DirectorySeparatorChar)));
                        if (!destination.StartsWith(stagingPrefix, StringComparison.OrdinalIgnoreCase))
                            throw new InstallException("Путь файла выходит за пределы папки установки: " + normalized);

                        string destinationDirectory = Path.GetDirectoryName(destination);
                        if (!string.IsNullOrEmpty(destinationDirectory))
                            Directory.CreateDirectory(destinationDirectory);

                        using (Stream input = entry.Open())
                        using (var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024))
                        {
                            input.CopyTo(output, 128 * 1024);
                        }

                        if (index % 10 == 0 || index == entries.Count - 1)
                        {
                            double percent = 12d + 55d * (index + 1) / Math.Max(1, entries.Count);
                            reportProgress?.Invoke(percent, "Распаковка файлов (" + (index + 1) + " из " + entries.Count + ")…");
                        }
                    }
                }

                log("Файлы распакованы во временную папку: " + stagingRoot);
                return relativePaths;
            }
        }

        public static void ExtractUninstaller(string destinationPath, Action<string> log)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(UninstallerResourceName))
            {
                if (stream == null)
                    throw new InstallException("В установщик не встроен деинсталлятор. Соберите установщик через scripts/Build-Installer.ps1.");
                string directory = Path.GetDirectoryName(destinationPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                using (var output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.CopyTo(output);
                }
            }
            log("Деинсталлятор подготовлен: " + destinationPath);
        }

        private static string NormalizeEntryName(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return null;
            string normalized = fullName.Replace('\\', '/');
            if (normalized.EndsWith("/", StringComparison.Ordinal)) return null;
            if (normalized.EndsWith("\\", StringComparison.Ordinal)) return null;
            if (normalized.StartsWith("/", StringComparison.Ordinal) || Path.IsPathRooted(normalized) || normalized.IndexOf(':') >= 0)
                throw new InstallException("Установочный пакет содержит абсолютный путь: " + fullName);
            string[] segments = normalized.Split('/');
            foreach (string segment in segments)
            {
                if (string.IsNullOrEmpty(segment) || segment == "." || segment == "..")
                    throw new InstallException("Установочный пакет содержит недопустимый путь: " + fullName);
            }
            return normalized;
        }

        private static string ComputeSha256(Stream stream)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(stream);
                var builder = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) builder.Append(b.ToString("x2"));
                return builder.ToString();
            }
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024) return (bytes / (1024d * 1024 * 1024)).ToString("0.0") + " ГБ";
            if (bytes >= 1024L * 1024) return (bytes / (1024d * 1024)).ToString("0.0") + " МБ";
            if (bytes >= 1024L) return (bytes / 1024d).ToString("0.0") + " КБ";
            return bytes + " Б";
        }
    }
}
