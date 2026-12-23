using System.IO;
using System.Linq;
using System.Xml;
using UnityEditor.Android;

namespace Solaria.EditorTools
{
    /// <summary>Adds what the in-app update needs to the Android manifest that Unity generates.</summary>
    sealed class UpdatePermissions : IPostGenerateGradleAndroidProject
    {
        const string Android = "http://schemas.android.com/apk/res/android";

        public int callbackOrder => 0;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            var file = Path.Combine(path, "src/main/AndroidManifest.xml");
            var xml = new XmlDocument();
            xml.Load(file);
            var manifest = xml.DocumentElement;
            foreach (var name in new[] { "android.permission.INTERNET", "android.permission.REQUEST_INSTALL_PACKAGES" })
            {
                if (manifest.GetElementsByTagName("uses-permission").Cast<XmlElement>().Any(e => e.GetAttribute("name", Android) == name)) continue;
                var node = xml.CreateElement("uses-permission");
                node.SetAttribute("name", Android, name);
                manifest.AppendChild(node);
            }
            xml.Save(file);
        }
    }
}
