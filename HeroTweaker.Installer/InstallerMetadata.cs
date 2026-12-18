using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace HeroTweaker.Installer
{
    [DataContract]
    public sealed class InstallerMetadata
    {
        [DataMember(Name = "version")]
        public string Version { get; set; }

        [DataMember(Name = "payloadSha256")]
        public string PayloadSha256 { get; set; }

        [DataMember(Name = "fileCount")]
        public int FileCount { get; set; }

        [DataMember(Name = "uncompressedBytes")]
        public long UncompressedBytes { get; set; }

        [DataMember(Name = "executableName")]
        public string ExecutableName { get; set; }

        [DataMember(Name = "builtAtUtc")]
        public string BuiltAtUtc { get; set; }

        public string DisplayVersion => string.IsNullOrWhiteSpace(Version) ? "0.9.8.5" : Version;
        public string ExecutableNameOrDefault => string.IsNullOrWhiteSpace(ExecutableName) ? "HeroTweaker.exe" : ExecutableName;

        public static InstallerMetadata LoadEmbedded()
        {
            try
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("HeroTweaker.Installer.metadata.json"))
                {
                    if (stream == null) return null;
                    var serializer = new DataContractJsonSerializer(typeof(InstallerMetadata));
                    var metadata = serializer.ReadObject(stream) as InstallerMetadata;
                    if (metadata == null) return null;
                    metadata.Version = metadata.DisplayVersion;
                    metadata.ExecutableName = metadata.ExecutableNameOrDefault;
                    metadata.PayloadSha256 = (metadata.PayloadSha256 ?? string.Empty).Trim().ToLowerInvariant();
                    return metadata;
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
