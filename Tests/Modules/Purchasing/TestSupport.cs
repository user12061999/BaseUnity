using System.IO;
using BaseUnity.Save;
using UnityEngine;

namespace BaseUnity.ModuleTests.Purchasing
{
    /// <summary>In-memory save that can be told to fail, to exercise rollback paths.</summary>
    internal sealed class MemorySave : ISaveStore
    {
        public string data;
        public bool fail;
        public int writes;

        public void Save<T>(string slot, T value, int version = 1) where T : class
        {
            if (fail) throw new IOException("disk full");
            data = JsonUtility.ToJson(value);
            writes++;
        }

        public bool TryLoad<T>(string slot, out T value, int version = 1) where T : class
        {
            value = data == null ? null : JsonUtility.FromJson<T>(data);
            return value != null;
        }

        public void Delete(string slot) { data = null; }
    }

    /// <summary>Settable UTC clock in seconds.</summary>
    internal sealed class ManualClock
    {
        public long now = 1_700_000_000;
        public long Now() => now;
    }
}
