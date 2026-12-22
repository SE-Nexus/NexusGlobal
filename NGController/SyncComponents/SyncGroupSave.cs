using NexusAPI.Utilities;
using NGController.Utils;
using NLog;
using System;
using System.IO;
using System.IO.Compression;
using System.Threading;

namespace NGController.SyncComponents
{
    /// <summary>
    /// The save shared by all servers in one sync group, with its own file and backups.
    /// </summary>
    public class SyncGroupSave
    {
        private static readonly TimeSpan CurrentSaveTimeout = TimeSpan.FromMilliseconds(100);

        private static Logger log = LogManager.GetCurrentClassLogger();

        public byte SyncGroup { get; }
        public string SaveFolder { get; }
        public string FilePath { get; }

        public byte[] LatestSave { get; private set; } = null;
        public bool NeedsBackup = false;

        private readonly Timer currentSaveTimer;
        private CancellationTokenSource currentSaveCancelToken = new CancellationTokenSource();
        private readonly object currentSaveLock = new object();

        /// <param name="rootFolder">The WorldSaves folder. Group 0 uses it directly, other groups use a folder inside it.</param>
        public SyncGroupSave(byte syncGroup, string rootFolder)
        {
            SyncGroup = syncGroup;
            SaveFolder = syncGroup == 0 ? rootFolder : Path.Combine(rootFolder, $"SyncGroup_{syncGroup}");
            FilePath = Path.Combine(SaveFolder, "sandbox.sbc");
            currentSaveTimer = new Timer(OnCurrentSaveTimer);

            if (File.Exists(FilePath))
            {
                LatestSave = File.ReadAllBytes(FilePath).Compress();
            }
            else
            {
                log.Warn($"GAME SAVE FOR SYNC GROUP {syncGroup} DOESNT EXSIST! IS THIS A NEW CONTROLLER OR SYNC GROUP? (YES = IGNORE, NO = YOU WIPED IT)");
            }
        }

        /// <summary>Replaces the save in memory only. It is written to file once a server saves.</summary>
        public void Import(byte[] uncompressed)
        {
            LatestSave = uncompressed.Compress();
        }

        public void Save(byte[] data)
        {
            currentSaveCancelToken.Cancel();
            currentSaveCancelToken = new CancellationTokenSource();

            LatestSave = data;
            NeedsBackup = true;

            currentSaveTimer.Change(CurrentSaveTimeout, Timeout.InfiniteTimeSpan);
        }

        /// <summary>Writes a backup if the save changed since the last one.</summary>
        public void BackupIfNeeded(int maxBackups)
        {
            try
            {
                if (NeedsBackup)
                {
                    UpdateBackups(LatestSave, maxBackups);
                    log.Info($"Saved {LatestSave.Length} bytes to file for sync group {SyncGroup}");
                }
            }
            catch (Exception ex)
            {
                // Handle the exception, e.g., log it or retry
                log.Fatal(ex, $"Failed to write message to file!");
            }
            finally
            {
                //Reset save data
                if (NeedsBackup)
                    NeedsBackup = false;
            }
        }

        private void UpdateBackups(byte[] latestSave, int minBackups)
        {
            if (latestSave == null)
                return;

            Directory.CreateDirectory(SaveFolder);

            string searchPattern = "*.bak";
            string[] backupFiles = Directory.GetFiles(SaveFolder, searchPattern);

            // Sort the backup files by their timestamp
            Array.Sort(backupFiles, StringComparer.OrdinalIgnoreCase);

            // Check if the number of backups is already at or above the minimum
            if (backupFiles.Length >= minBackups)
            {
                // Delete the oldest backup files until the number of backups reaches the minimum
                int filesToDelete = backupFiles.Length - minBackups + 1;
                for (int i = 0; i < filesToDelete; i++)
                {
                    File.Delete(backupFiles[i]);
                }
            }

            DateTime currentTimeStamp = DateTime.Now;
            string backupFileName = $"sandbox_{currentTimeStamp:yyyyMMddHHmmss}.bak";
            string backupFilePath = Path.Combine(SaveFolder, backupFileName);

            // Rename the existing file to the backup file
            using (MemoryStream mem = new MemoryStream(latestSave))
            using (DeflateStream dstream = new DeflateStream(mem, CompressionMode.Decompress))
            using (FileStream fs = File.Create(backupFilePath))
            {
                dstream.CopyTo(fs);
            }

            log.Info("Finished creating backup file " + backupFileName);
        }

        private void OnCurrentSaveTimer(object state)
        {
            byte[] data = LatestSave;
            if (data == null || data.Length == 0)
                return;

            CancellationToken cancelToken = currentSaveCancelToken.Token;

            try
            {
                using (MemoryStream mem = new MemoryStream(data))
                using (DeflateStream dstream = new DeflateStream(mem, CompressionMode.Decompress))
                {
                    if(cancelToken.IsCancellationRequested)
                        return;

                    lock(currentSaveLock)
                    {
                        Directory.CreateDirectory(SaveFolder);
                        using (FileStream file = File.Create(FilePath))
                        {
                            StreamUtils.CopyTo(dstream, file, cancelToken);
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                log.Error(ex, "Failed to save sandbox.sbc!");
            }

        }
    }
}
