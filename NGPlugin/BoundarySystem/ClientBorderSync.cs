using NexusAPI.ConfigAPI;
using NGPlugin.BoundarySystem.Sectors;
using NGPlugin.Config;
using NLog;
using ProtoBuf;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using NGPlugin.SyncComponents.Players;

namespace NGPlugin.BoundarySystem
{
    internal class ClientBorderSync : SyncBase
    {
        private readonly Configs config;

        public ClientBorderSync(Configs config)
        {
            this.config = config;
        }

        private const ushort BorderNetId = 2938;
        private static Logger Log = LogManager.GetCurrentClassLogger();

        private byte[] sectorData;
        private SectorData[] sectors;


        public override bool ShouldRun()
        {
            return RegionHandler.isSectored;
        }

        public override void Initialize()
        {
            IEnumerable<SectorAPI> sectors = RegionHandler.ThisCluster.ChildSectors;
            if (sectors != null && sectors.Any())
            {
                this.sectors = sectors.Select(x => x.GetData()).ToArray();
                sectorData = MyAPIGateway.Utilities.SerializeToBinary(new ClientSectorMessage(this.sectors, config.ClientBorderRaycastDistance));
                PlayerEvents.joinCompleted += PlayerEvents_joinCompleted;
            }
            else
            {
                this.sectors = Array.Empty<SectorData>();
                sectorData = Array.Empty<byte>();
                Log.Warn("No valid sectors found");
            }

        }

        private void PlayerEvents_joinCompleted(object sender, ulong steamId)
        {
            if (!MySession.Static.Players.TryGetPlayerBySteamId(steamId, out MyPlayer p))
            {
                Log.Fatal("Failed to get MyPlayer!");
                return;
            }

            Log.Info("Sending " + sectors.Length + " sectors to " + steamId);
            MyAPIGateway.Multiplayer.SendMessageTo(BorderNetId, sectorData, steamId);
        }


        [ProtoContract]
        private class ClientSectorMessage
        {
            [ProtoMember(1)]
            public SectorData[] Sectors { get; set; }


            [ProtoMember(2), DefaultValue((double)10000)]
            public double RayCastDistance { get; set; } = 10000;

            public ClientSectorMessage() { }

            public ClientSectorMessage(SectorData[] sectors, double rayCastDistance)
            {
                Sectors = sectors;
                RayCastDistance = rayCastDistance;
            }
        }
    }
}
