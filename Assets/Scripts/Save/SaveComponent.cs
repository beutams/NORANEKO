using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Noraneko.Save
{
    [DisallowMultipleComponent]
    public sealed class SaveComponent : GameFrameworkComponent
    {
        public const int GameSlotCount = 3;
        private const int GlobalSaveVersion = 1;

        [Serializable]
        private sealed class GlobalSaveData
        {
            public int version;
            public List<GlobalSection> sections;
        }

        [Serializable]
        private sealed class GlobalSection
        {
            public string key;
            public string payload;
        }

        private readonly object fileLock = new();
        private string saveDirectory;
        private string GlobalPath => Path.Combine(saveDirectory, "Global.json");

        protected override void Awake()
        {
            saveDirectory = Path.Combine(Application.persistentDataPath, "Saves");
            base.Awake();
        }

        public bool TryLoadGlobalSection(string key, out byte[] data)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("需要指定存档分区。", nameof(key));
            lock (fileLock)
            {
                var entry = ReadGlobal().sections.Find(section => section.key == key);
                data = entry == null ? null : Convert.FromBase64String(entry.payload);
                return entry != null;
            }
        }

        public void SaveGlobalSection(string key, byte[] data)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("需要指定存档分区。", nameof(key));
            if (data == null) throw new ArgumentNullException(nameof(data));

            lock (fileLock)
            {
                var global = ReadGlobal();
                var entry = global.sections.Find(section => section.key == key);
                if (entry == null)
                {
                    entry = new GlobalSection { key = key };
                    global.sections.Add(entry);
                }
                entry.payload = Convert.ToBase64String(data);
                WriteFile(GlobalPath, Encoding.UTF8.GetBytes(JsonUtility.ToJson(global)));
            }
        }

        public bool HasGameSave(int slot) => File.Exists(GetSlotPath(slot));

        public bool TryLoadGame(int slot, out byte[] data)
        {
            lock (fileLock) return TryReadFile(GetSlotPath(slot), out data);
        }

        public void SaveGame(int slot, byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            lock (fileLock) WriteFile(GetSlotPath(slot), data);
        }

        private string GetSlotPath(int slot)
        {
            if (slot < 1 || slot > GameSlotCount) throw new ArgumentOutOfRangeException(nameof(slot));
            return Path.Combine(saveDirectory, $"Slot{slot}.sav");
        }

        private GlobalSaveData ReadGlobal()
        {
            if (!TryReadFile(GlobalPath, out var data))
                return new GlobalSaveData { version = GlobalSaveVersion, sections = new List<GlobalSection>() };

            var global = JsonUtility.FromJson<GlobalSaveData>(Encoding.UTF8.GetString(data));
            if (global == null || global.version != GlobalSaveVersion || global.sections == null)
                throw new InvalidDataException("全局存档格式无效或版本不兼容。");

            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var section in global.sections)
            {
                if (section == null || string.IsNullOrWhiteSpace(section.key) || section.payload == null || !keys.Add(section.key))
                    throw new InvalidDataException("全局存档分区无效。");
            }
            return global;
        }

        private static bool TryReadFile(string path, out byte[] data)
        {
            try
            {
                data = File.ReadAllBytes(path);
                return true;
            }
            catch (FileNotFoundException)
            {
                data = null;
                return false;
            }
            catch (DirectoryNotFoundException)
            {
                data = null;
                return false;
            }
        }

        private void WriteFile(string path, byte[] data)
        {
            Directory.CreateDirectory(saveDirectory);
            var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporaryPath, data);
                if (File.Exists(path)) File.Replace(temporaryPath, path, null);
                else File.Move(temporaryPath, path);
            }
            finally
            {
                File.Delete(temporaryPath);
            }
        }
    }
}
