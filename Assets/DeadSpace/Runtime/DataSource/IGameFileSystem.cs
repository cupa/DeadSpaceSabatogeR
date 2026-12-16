using System;
using System.Collections.Generic;
using System.IO;

namespace DeadSpace.DataSource
{
    /// <summary>
    /// Read-only view of the original game's files. Paths use forward slashes and are relative
    /// to the game's asset root, e.g. "models/boss.m3g" or "maps/01_gov_01.scene.sb".
    /// </summary>
    public interface IGameFileSystem : IDisposable
    {
        bool Exists(string path);

        /// <summary>Reads a whole file. Thread-safe.</summary>
        byte[] ReadAllBytes(string path);

        /// <summary>Opens a file for reading. The returned stream is owned by the caller. Thread-safe.</summary>
        Stream OpenRead(string path);

        /// <summary>Lists the files under a directory prefix ("" for all), e.g. "sounds/music/".</summary>
        IEnumerable<string> Enumerate(string directoryPrefix);
    }
}
