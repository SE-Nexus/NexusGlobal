using NexusAPI.Networking;
using NexusAPI.Structures;
using NGController.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Timers;
using NLog;
using System.Threading.Tasks;
using NexusAPI.Messages;

namespace NGController.SyncComponents
{
    public class SaveSync : ControllerServiceAPI
    {
        private static Logger log = LogManager.GetCurrentClassLogger();

        public string SaveFolder { get; private set; }

        /// <summary>Raised with the sync group and its new save size whenever a save changes. May fire on any thread.</summary>
        public event Action<byte, uint> SandboxSizeChanged;

        // One save per sync group, loaded the first time the group is used
        private readonly Dictionary<byte, SyncGroupSave> groupSaves = new Dictionary<byte, SyncGroupSave>();

        private readonly Timer backupSaveTimer;
        private readonly ControllerConfigService configs;
        private readonly OnlineServerSync onlineServers;
        private readonly SyncGroupService syncGroups;

        public SaveSync(ControllerConfigService configs, OnlineServerSync onlineServers, SyncGroupService syncGroups)
        {
            this.configs = configs;
            this.onlineServers = onlineServers;
            this.syncGroups = syncGroups;

            backupSaveTimer = new Timer(TimeSpan.FromMinutes(configs.MainConfigs.BackupSaveTimeIntervalMin));
            backupSaveTimer.Elapsed += SaveTimer_Elapsed;
            backupSaveTimer.AutoReset = false;

            SaveFolder = Path.Combine(ControllerConfigService.ApplicationLocation, "WorldSaves");
            Directory.CreateDirectory(SaveFolder);

            GetGroupSave(0);

            backupSaveTimer.Start();
        }


        public override void StartNetworking()
        {
            NetRequestReply.TrySubscribe(NexusAPI.Structures.DirectMsgType.SaveRequest, GetSaveResponse);
            NetSubscriber.TrySubscribe(MessageType.SavePublished, ProcessSaveReceived);
        }

        private SyncGroupSave GetGroupSave(byte syncGroup)
        {
            lock (groupSaves)
            {
                if (!groupSaves.TryGetValue(syncGroup, out SyncGroupSave save))
                {
                    save = new SyncGroupSave(syncGroup, SaveFolder);
                    groupSaves.Add(syncGroup, save);
                }

                return save;
            }
        }

        /// <summary>Size in bytes of the group's latest save as held in memory (compressed or not, as received).</summary>
        public uint GetSandboxSize(byte syncGroup)
        {
            return (uint)(GetGroupSave(syncGroup).LatestSave?.Length ?? 0);
        }

        /// <summary>Imports a save for one sync group. All servers in that group need to be offline.</summary>
        public bool LoadOverride(byte syncGroup, byte[] uncompressed)
        {
            if (onlineServers.onlineServers.Any(x => syncGroups.GetGroup(x.ServerId) == syncGroup))
                return false;


            GetGroupSave(syncGroup).Import(uncompressed);
            SandboxSizeChanged?.Invoke(syncGroup, GetSandboxSize(syncGroup));

            return true;
        }



        private void SaveTimer_Elapsed(object sender, ElapsedEventArgs e)
        {
            List<SyncGroupSave> saves;
            lock (groupSaves)
                saves = groupSaves.Values.ToList();

            foreach (SyncGroupSave save in saves)
                save.BackupIfNeeded(configs.MainConfigs.MaxSandboxBackups);

            //Reset timer check
            backupSaveTimer.Start();
        }

        //Should only be save request
        private Task<bool> GetSaveResponse(Msg Received)
        {
            if (!Received.GetMessage(out ServerSaveStructure msg) || !msg.RequestingSave)
                return Task.FromResult(false);


            byte syncGroup = syncGroups.GetGroup(Received.fromServer);
            byte[] latestSave = GetGroupSave(syncGroup).LatestSave;
            if (latestSave == null)
            {
                msg.EmptySave = true;
                log.Warn($"This is new save for sync group {syncGroup}!");

            }
            else
            {
                msg.EmptySave = false;
                msg.SaveData = latestSave;
            }

            Received.UpdateMessageData(msg);
            return Task.FromResult(true);
        }


        private void ProcessSaveReceived(Msg Received)
        {
            if (Received.fromServer <= 1)
                return;


            if (!Received.GetMessage(out ServerSaveStructure msg) || msg.RequestingSave)
                return;

            Save(syncGroups.GetGroup(Received.fromServer), msg.SaveData);
        }

        public void Save(byte syncGroup, byte[] data)
        {
            CommandSync.GetQueue(syncGroup).Clear();
            GetGroupSave(syncGroup).Save(data);

            SandboxSizeChanged?.Invoke(syncGroup, (uint)data.Length);
        }




    }
}
