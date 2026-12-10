using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Tasks;

namespace Windows4Windows.Services
{
    /// <summary>Une version publiée sur GitHub.</summary>
    public record ReleaseInfo(Version Version, string Tag, string Notes, string PageUrl, string? SetupUrl);

    /// <summary>Vérifie les releases GitHub et installe une nouvelle version avec l'installateur.</summary>
    public static class UpdateService
    {
        private const string LatestReleaseApi = "https://api.github.com/repos/Amo182/Windows4Windows/releases/latest";
        public const string ReleasesPage = "https://github.com/Amo182/Windows4Windows/releases";

        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Windows4Windows", App.VersionLabel.TrimStart('V')));
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            return client;
        }

        public static Version CurrentVersion
        {
            get
            {
                var v = typeof(UpdateService).Assembly.GetName().Version ?? new Version(0, 0, 0);
                return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            }
        }

        /// <summary>L'app tourne-t-elle depuis le dossier de l'installateur (et non en version portable) ?</summary>
        public static bool IsInstalled
        {
            get
            {
                var installDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Windows4Windows");
                var exeDir = Path.GetDirectoryName(Environment.ProcessPath ?? "") ?? "";
                return string.Equals(exeDir.TrimEnd('\\'), installDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>Renvoie la dernière release si elle est plus récente que la version en cours, sinon null.</summary>
        public static async Task<ReleaseInfo?> CheckAsync()
        {
            using var response = await Http.GetAsync(LatestReleaseApi);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = doc.RootElement;

            var tag = root.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('V', 'v'), out var latest) || latest <= CurrentVersion)
            {
                return null;
            }

            string? setupUrl = null;
            if (root.TryGetProperty("assets", out var assets))
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.GetProperty("name").GetString() ?? "";
                    if (name.StartsWith("Windows4Windows-Setup-", StringComparison.OrdinalIgnoreCase) &&
                        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        setupUrl = asset.GetProperty("browser_download_url").GetString();
                    }
                }
            }

            var notes = root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "";
            var page = root.TryGetProperty("html_url", out var url) ? url.GetString() ?? ReleasesPage : ReleasesPage;
            return new ReleaseInfo(latest, tag, notes, page, setupUrl);
        }

        /// <summary>Télécharge l'installateur dans le dossier temporaire et renvoie son chemin.</summary>
        public static async Task<string> DownloadSetupAsync(ReleaseInfo release, IProgress<double>? progress = null)
        {
            if (release.SetupUrl == null)
            {
                throw new InvalidOperationException("Cette version ne contient pas d'installateur.");
            }
            var path = Path.Combine(Path.GetTempPath(), $"Windows4Windows-Setup-{release.Tag}.exe");

            using var response = await Http.GetAsync(release.SetupUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? -1;

            await using (var input = await response.Content.ReadAsStreamAsync())
            await using (var output = File.Create(path))
            {
                var buffer = new byte[81920];
                long read = 0;
                int n;
                while ((n = await input.ReadAsync(buffer)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, n));
                    read += n;
                    if (total > 0)
                    {
                        progress?.Report((double)read / total);
                    }
                }
            }
            return path;
        }

        /// <summary>Lance l'installateur en mode silencieux. Il ferme l'app, la met à jour puis la relance.</summary>
        public static void RunSetup(string setupPath)
        {
            Process.Start(new ProcessStartInfo(setupPath)
            {
                Arguments = "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS",
                UseShellExecute = true
            });
        }

        public static void OpenInBrowser(string url)
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
    }
}
