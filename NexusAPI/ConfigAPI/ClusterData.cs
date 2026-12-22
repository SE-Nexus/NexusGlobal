using ProtoBuf;
using System.ComponentModel;

namespace NexusAPI.ConfigAPI
{
    [ProtoContract]
    public class ClusterData
    {
        public ClusterData() { }

        [ProtoMember(5)] public byte ClusterID { get; set; }
        [ProtoMember(10), DefaultValue("New Cluster")] public string ClusterName { get; set; } = "New Cluster";
        [ProtoMember(15), DefaultValue("Cluster Description")] public string ClusterDescription { get; set; } = "Cluster Description";
        [ProtoMember(20)] public byte LobbyServerID { get; set; }
        [ProtoMember(25), DefaultValue((ushort)10)] public ushort GeneralSectorID { get; set; } = 10;
        [ProtoMember(30)] public byte SyncGroup { get; set; }

    }
}
