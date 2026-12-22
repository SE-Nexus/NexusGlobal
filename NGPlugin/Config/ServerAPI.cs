using NexusAPI.ConfigAPI;
using NGPlugin.BoundarySystem.Sectors;
using System.Collections.Generic;
using System.Linq;

namespace NGPlugin.Config
{
    public class ServerAPI : ServerNet
    {
        private readonly ServerData _data;

        public ServerAPI(ServerData data) 
        {
            this._data = data;
        }

        //This is processed on torch side
        public ClusterAPI ParentCluster { get; set; }

        public List<SectorAPI> ChildSectors { get; set; } = new List<SectorAPI>();
        public bool HasSectors => ChildSectors.Count > 0;

        public string Name => _data.Name;
        public byte ServerID => _data.ServerID;
        public byte OnClusterID => _data.OnClusterID;
        public string GameIPAddress => _data.GameIPAddress;
        public ushort GamePort => _data.GamePort;
        public ServerType SectorType => _data.SectorType;
        public ushort SelectedConfigGroup => _data.SelectedConfigGroup;
        public string ServerAbbreviation => _data.ServerAbbreviation;
        public string PlayerEventScript => _data.PlayerEventScript;

        public byte LobbyServerID => _data.LobbyServerID;

        //Sectored servers use the sync group of their cluster
        public byte SyncGroup => SyncGroups.GetGroup(_data, ControllerConfig.clusterAPIs.Select(x => x.GetData()));

        public ServerData GetData()
        {
            return _data;
        } 
    }
}
