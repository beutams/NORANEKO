using System;
using System.IO;

namespace Noraneko.Resource
{
    public static class AssetPath
    {
        private const string AssetsRoot = "Assets";
        private const string PrefabRoot = AssetsRoot + "/Prefab";
        private const string UIRoot = PrefabRoot + "/UI";
        private const string UnitRoot = PrefabRoot + "/Unit";
        private const string AudioRoot = AssetsRoot + "/Audio";
        private const string VideoRoot = AssetsRoot + "/Video";

        public static string GetUI(string name) => Build(UIRoot, name, ".prefab");

        public static string GetUnit(string name) => Build(UnitRoot, name, ".prefab");

        public static string GetPrefab(string name) => Build(PrefabRoot, name, ".prefab");

        public static string GetAudio(string name) => Build(AudioRoot, name, ".wav");

        public static string GetVideo(string name) => Build(VideoRoot, name, ".mp4");

        public static string GetAsset(string relativePath) => Build(AssetsRoot, relativePath);

        private static string Build(string root, string name, string defaultExtension = "")
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("需要指定资源的相对名称。", nameof(name));

            var relativePath = name.Replace('\\', '/');
            if (relativePath.Contains(':'))
                throw new ArgumentException("资源名称必须使用相对路径。", nameof(name));

            foreach (var segment in relativePath.Split('/'))
            {
                if (string.IsNullOrWhiteSpace(segment) || segment == "." || segment == "..")
                    throw new ArgumentException("资源名称必须使用有效的相对路径。", nameof(name));
            }

            if (!Path.HasExtension(relativePath))
                relativePath += defaultExtension;

            return root + "/" + relativePath;
        }
    }
}
