using NexusAPI.ConfigAPI;
using NexusAPI.Utilities;
using NGPlugin.BoundarySystem.Sectors;
using System.Collections.Generic;

namespace NGPlugin.Config
{
    public class ClusterAPI
    {
        private ClusterData _data;

        public ClusterAPI(ClusterData data)
        {
            this._data = data;
        }

        public List<ServerAPI> ChildServers { get; set; } = new List<ServerAPI>();

        public List<SectorAPI> ChildSectors { get; set; } = new List<SectorAPI>();

        public SectorAPI GeneralSector { get; set; }

        public TreeNode<SectorAPI> SectorTree { get; set; }

        public byte ClusterID => _data.ClusterID;

        public string ClusterName => _data.ClusterName;


        public ushort GeneralSectorID => _data.GeneralSectorID;

        public byte SyncGroup => _data.SyncGroup;

        public ClusterData GetData()
        {
            return _data;
        }
    }
}
