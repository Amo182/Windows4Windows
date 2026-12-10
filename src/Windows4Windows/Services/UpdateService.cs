using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Linq;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

namespace Windows4Windows.Services
{
    /// <summary>Une version publiée sur GitHub.</summary>
    public record ReleaseInfo(Version Version, string Tag, string Notes, string PageUrl, string? SetupUrl,
        string? SetupName, string? ChecksumsUrl);

    /// <summary>
    /// Vérifie les releases GitHub et installe une nouvelle version avec l'installateur.
    /// Sécurité : téléchargement uniquement depuis GitHub en HTTPS, empreinte SHA-256 vérifiée
    /// avec le fichier SHA256SUMS.txt publié dans la release, fichier temporaire au nom aléatoire.
    /// </summary>
    public static class UpdateService
    {
        private const string LatestReleaseApi = "https://api.github.com/repos/Amo182/Windows4Windows/releases/latest";
        public const string ReleasesPage = "https://github.com/Amo182/Windows4Windows/releases";
        public const string ChecksumsFileName = "SHA256SUMS.txt";

        /// <summary>Domaines d'où un fichier de mise à jour peut être téléchargé (GitHub et son stockage des releases).</summary>
        private static readonly string[] AllowedHosts =
        {
            "github.com",
            "objects.githubusercontent.com",
            "release-assets.githubusercontent.com"
        };

        private static bool IsAllowed(Uri? uri) =>
            uri != null && uri.Scheme == Uri.UriSchemeHttps &&
            AllowedHosts.Any(h => string.Equals(uri.Host, h, StringComparison.OrdinalIgnoreCase));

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

            string? setupUrl = null, setupName = null, checksumsUrl = null;
            if (root.TryGetProperty("assets", out var assets))
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.GetProperty("name").GetString() ?? "";
                    var assetUrl = asset.GetProperty("browser_download_url").GetString();
                    if (name.StartsWith("Windows4Windows-Setup-", StringComparison.OrdinalIgnoreCase) &&
                        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        setupUrl = assetUrl;
                        setupName = name;
                    }
                    else if (string.Equals(name, ChecksumsFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        checksumsUrl = assetUrl;
                    }
                }
            }

            var notes = root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "";
            var page = root.TryGetProperty("html_url", out var url) ? url.GetString() ?? ReleasesPage : ReleasesPage;
            return new ReleaseInfo(latest, tag, notes, page, setupUrl, setupName, checksumsUrl);
        }

        /// <summary>
        /// Télécharge l'installateur dans un dossier temporaire au nom aléatoire, vérifie son empreinte SHA-256
        /// et renvoie son chemin. Lève une exception si quoi que ce soit ne va pas : rien n'est alors exécuté.
        /// </summary>
        public static async Task<string> DownloadSetupAsync(ReleaseInfo release, IProgress<double>? progress = null)
        {
            if (release.SetupUrl == null || release.SetupName == null)
            {
                throw new InvalidOperationException("Cette version ne contient pas d'installateur.");
            }
            if (release.ChecksumsUrl == null)
            {
                throw new InvalidOperationException(
                    $"Cette version ne publie pas d'empreinte ({ChecksumsFileName}) : mise à jour automatique refusée.");
            }

            var expected = await GetExpectedHashAsync(release.ChecksumsUrl, release.SetupName);

            var folder = Path.Combine(Path.GetTempPath(), "Windows4Windows-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, release.SetupName);

            using (var response = await GetCheckedAsync(release.SetupUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                var total = response.Content.Headers.ContentLength ?? -1;
                await using var input = await response.Content.ReadAsStreamAsync();
                await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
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

            var actual = await ComputeHashAsync(path);
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(path); } catch (Exception) { }
                Log.Error($"Empreinte invalide pour {release.SetupName} : attendu {expected}, obtenu {actual}");
                throw new InvalidOperationException("L'installateur téléchargé ne correspond pas à l'empreinte publiée. Mise à jour annulée.");
            }
            Log.Info($"Installateur {release.SetupName} téléchargé et vérifié (SHA-256 {actual})");
            return path;
        }

        /// <summary>GET qui refuse toute adresse (y compris après redirection) hors des domaines GitHub autorisés.</summary>
        private static async Task<HttpResponseMessage> GetCheckedAsync(string url, HttpCompletionOption option)
        {
            if (!IsAllowed(new Uri(url)))
            {
                throw new InvalidOperationException($"Adresse de téléchargement refusée : {url}");
            }
            var response = await Http.GetAsync(url, option);
            if (!IsAllowed(response.RequestMessage?.RequestUri))
            {
                response.Dispose();
                throw new InvalidOperationException("Redirection vers un domaine non autorisé : téléchargement refusé.");
            }
            response.EnsureSuccessStatusCode();
            return response;
        }

        /// <summary>Lit SHA256SUMS.txt (format « empreinte  nom-du-fichier ») et renvoie l'empreinte attendue.</summary>
        private static async Task<string> GetExpectedHashAsync(string checksumsUrl, string fileName)
        {
            using var response = await GetCheckedAsync(checksumsUrl, HttpCompletionOption.ResponseContentRead);
            var text = await response.Content.ReadAsStringAsync();
            foreach (var line in text.Split('\n'))
            {
                var parts = line.Trim().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2 &&
                    string.Equals(parts[1].TrimStart('*').Trim(), fileName, StringComparison.OrdinalIgnoreCase) &&
                    parts[0].Length == 64)
                {
                    return parts[0];
                }
            }
            throw new InvalidOperationException($"Empreinte de {fileName} absente de {ChecksumsFileName}.");
        }

        private static async Task<string> ComputeHashAsync(string path)
        {
            await using var stream = File.OpenRead(path);
            var hash = await SHA256.HashDataAsync(stream);
            return Convert.ToHexString(hash);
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
