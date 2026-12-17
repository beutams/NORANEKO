using System;
using System.IO;
using UnityEngine.Scripting;
using UnityGameFramework.Runtime;

namespace Noraneko.Save
{
    [Preserve]
    public sealed class GlobalSaveSettingHelper : DefaultSettingHelper
    {
        private const string SettingsSection = "UserSettings";

        public override bool Load()
        {
            try
            {
                if (GetSaveComponent().TryLoadGlobalSection(SettingsSection, out var data))
                {
                    using var stream = new MemoryStream(data, false);
                    return Serializer.Deserialize(stream) != null;
                }

                if (!File.Exists(FilePath)) return true;
                return base.Load() && Save();
            }
            catch (Exception exception)
            {
                Log.Warning("无法从全局存档读取用户设置。{0}", exception);
                return false;
            }
        }

        public override bool Save()
        {
            try
            {
                using var stream = new MemoryStream();
                if (!Serializer.Serialize(stream, Setting)) return false;

                GetSaveComponent().SaveGlobalSection(SettingsSection, stream.ToArray());
                return true;
            }
            catch (Exception exception)
            {
                Log.Warning("无法将用户设置写入全局存档。{0}", exception);
                return false;
            }
        }

        private static SaveComponent GetSaveComponent()
        {
            var save = GameEntry.GetComponent<SaveComponent>();
            if (save == null) throw new InvalidOperationException("未注册 SaveComponent。");
            return save;
        }
    }
}
