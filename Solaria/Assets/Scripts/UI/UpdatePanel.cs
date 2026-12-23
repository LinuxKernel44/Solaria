using System;
using UnityEngine;
using UnityEngine.UI;

namespace Solaria
{
    /// <summary>Keeps the update screen in step with the updater.</summary>
    public sealed class UpdatePanel : MonoBehaviour
    {
        public Text status;
        public Updater.State shown;
        public Action redraw;

        void Update()
        {
            var updater = Updater.Instance;
            if (updater.Now != shown)
            {
                // the player asked for "download and install": go on by itself while this screen is open
                bool downloaded = updater.Now == Updater.State.Ready && (shown == Updater.State.Downloading || shown == Updater.State.Verifying);
                if (downloaded) updater.Install();
                shown = updater.Now;
                redraw();
            }
            else if (shown == Updater.State.Downloading && status != null)
                status.text = $"Downloading…  {updater.Progress * 100:0}%";
        }
    }

    /// <summary>On the title screen: shows the update screen once when a new version is found.</summary>
    public sealed class UpdateWatcher : MonoBehaviour
    {
        static bool offered;
        public Action offer;

        void Update()
        {
            if (offered || Updater.Instance.Now != Updater.State.Available) return;
            offered = true;
            offer();
        }
    }
}
