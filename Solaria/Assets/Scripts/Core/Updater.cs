using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace Solaria
{
    /// <summary>
    /// In-app updates from the GitHub releases: check, download, verify, install.
    /// Nothing is downloaded or installed without the player asking for it.
    /// </summary>
    public sealed class Updater : MonoBehaviour
    {
        public enum State { Idle, Checking, UpToDate, Available, Downloading, Verifying, NeedsPermission, Ready, Installing, Failed }

        const string LatestRelease = "https://api.github.com/repos/LinuxKernel44/Solaria/releases/latest";
        const string Installer = "io.github.linuxkernel44.solaria.update.UpdateInstaller";

        [Serializable] class Asset { public string name, browser_download_url, digest; public long size; }
        [Serializable] class Release { public string tag_name, body; public Asset[] assets; }

        static Updater instance;

        /// <summary>One updater for the whole session: it survives the return to the title screen.</summary>
        public static Updater Instance
        {
            get
            {
                if (instance == null)
                {
                    var go = new GameObject("updater");
                    DontDestroyOnLoad(go);
                    instance = go.AddComponent<Updater>();
                    instance.Clean();
                }
                return instance;
            }
        }

        public State Now { get; private set; }
        public string Latest { get; private set; }
        public string Notes { get; private set; } = "";
        public string Error { get; private set; }
        public long Size => asset?.size ?? 0;
        public float Progress { get; private set; }
        /// <summary>A newer version is known, whatever is being done about it.</summary>
        public bool HasUpdate => asset != null;
        public static string Current => Application.version;

        Asset asset;
        UnityWebRequest download;
        bool canceled;

        static string Folder => Path.Combine(Application.persistentDataPath, "updates");
        string Apk => Path.Combine(Folder, $"Solaria-{Latest}.apk");
        bool Busy => Now == State.Checking || Now == State.Downloading || Now == State.Verifying;

        // drops the files of updates already installed, and unfinished downloads
        void Clean()
        {
            try
            {
                if (!Directory.Exists(Folder)) return;
                foreach (var file in Directory.GetFiles(Folder))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    bool newer = file.EndsWith(".apk") && Version.TryParse(name.Substring(name.IndexOf('-') + 1), out var v)
                                 && Version.TryParse(Current, out var current) && v > current;
                    if (!newer) File.Delete(file);
                }
            }
            catch (IOException e) { Debug.LogException(e); }
        }

        void Fail(string message)
        {
            Error = message;
            Now = State.Failed;
        }

        public void Check()
        {
            if (!Busy && Now != State.Installing) StartCoroutine(CheckRoutine());
        }

        IEnumerator CheckRoutine()
        {
            Now = State.Checking;
            using var request = UnityWebRequest.Get(LatestRelease);
            request.SetRequestHeader("Accept", "application/vnd.github+json");
            request.SetRequestHeader("User-Agent", "Solaria");
            request.timeout = 15;
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
            {
                Fail(request.responseCode == 403 || request.responseCode == 429
                    ? "GitHub is limiting requests. Try again in an hour."
                    : "Could not reach the update server. Check your internet connection.");
                yield break;
            }
            Release release = null;
            try { release = JsonUtility.FromJson<Release>(request.downloadHandler.text); }
            catch (ArgumentException e) { Debug.LogException(e); }
            var file = release?.assets?.FirstOrDefault(a => a.name.EndsWith(".apk"));
            if (file == null || !Version.TryParse(release.tag_name?.TrimStart('v') ?? "", out var latest) || !Version.TryParse(Current, out var current))
            {
                Fail("The latest release cannot be read.");
                yield break;
            }
            Latest = latest.ToString();
            Notes = release.body ?? "";
            asset = latest > current ? file : null;
            Now = asset != null ? State.Available : State.UpToDate;
        }

        public void Download()
        {
            if (asset != null && !Busy) StartCoroutine(DownloadRoutine());
        }

        public void CancelDownload()
        {
            if (Now != State.Downloading) return;
            canceled = true;
            download?.Abort();
        }

        IEnumerator DownloadRoutine()
        {
            canceled = false;
            Progress = 0;
            Now = State.Downloading;
            var partial = Apk + ".part";
            try { Directory.CreateDirectory(Folder); }
            catch (IOException e) { Fail(e.Message); yield break; }

            // a file downloaded earlier is used again if it is still intact
            if (!File.Exists(Apk) || new FileInfo(Apk).Length != asset.size)
            {
                string reason = null;
                using (download = UnityWebRequest.Get(asset.browser_download_url))
                {
                    download.downloadHandler = new DownloadHandlerFile(partial) { removeFileOnAbort = true };
                    download.SetRequestHeader("User-Agent", "Solaria");
                    var sent = download.SendWebRequest();
                    while (!sent.isDone)
                    {
                        Progress = Mathf.Clamp01((float)download.downloadedBytes / Mathf.Max(1, asset.size));
                        yield return null;
                    }
                    if (download.result != UnityWebRequest.Result.Success) reason = download.error;
                }
                download = null;
                if (canceled || reason != null)
                {
                    if (File.Exists(partial)) File.Delete(partial);
                    if (canceled) Now = State.Available;
                    else Fail($"The download failed ({reason}). Check your connection and free storage.");
                    yield break;
                }
                if (File.Exists(Apk)) File.Delete(Apk);
                File.Move(partial, Apk);
            }

            // the file must be exactly the one published
            Now = State.Verifying;
            var check = Task.Run((Func<string>)Hash);
            while (!check.IsCompleted) yield return null;
            var expected = asset.digest;
            if (check.IsFaulted || new FileInfo(Apk).Length != asset.size ||
                (!string.IsNullOrEmpty(expected) && !string.Equals(expected, "sha256:" + check.Result, StringComparison.OrdinalIgnoreCase)))
            {
                File.Delete(Apk);
                Fail("The downloaded file is damaged. Please try again.");
                yield break;
            }
            Now = State.Ready;
        }

        string Hash()
        {
            using var stream = File.OpenRead(Apk);
            using var sha = SHA256.Create();
            return string.Concat(sha.ComputeHash(stream).Select(b => b.ToString("x2")));
        }

        /// <summary>Hands the file to Android, which asks the player to confirm.</summary>
        public void Install()
        {
            if (Now != State.Ready && Now != State.Installing && Now != State.NeedsPermission) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            using var installer = new AndroidJavaClass(Installer);
            var activity = UnityEngine.Android.AndroidApplication.currentActivity;
            if (!installer.CallStatic<bool>("allowed", activity)) { Now = State.NeedsPermission; return; }
            installer.CallStatic("install", activity, Apk);
            Now = State.Installing;
#else
            Fail("Updates can only be installed on Android.");
#endif
        }

        public void OpenPermission()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using var installer = new AndroidJavaClass(Installer);
            installer.CallStatic("openPermission", UnityEngine.Android.AndroidApplication.currentActivity);
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        void Update()
        {
            if (Now != State.Installing) return;
            using var installer = new AndroidJavaClass(Installer);
            var status = installer.CallStatic<string>("status");
            if (status == "canceled") Now = State.Ready;
            else if (status.StartsWith("error:")) Fail(status.Substring(6));
        }

        // back from the Android settings with the permission granted
        void OnApplicationFocus(bool focus)
        {
            if (!focus || Now != State.NeedsPermission) return;
            using var installer = new AndroidJavaClass(Installer);
            if (installer.CallStatic<bool>("allowed", UnityEngine.Android.AndroidApplication.currentActivity)) Now = State.Ready;
        }
#endif
    }
}
