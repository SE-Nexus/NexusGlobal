using ProtoBuf;
using System.ComponentModel;

namespace NexusAPI.ConfigAPI
{


    [ProtoContract]
    public class ServerData : ServerNet
    {
        public ServerData() { }

        [ProtoMember(1), DefaultValue("NewServer")] public string Name { get; set; } = "NewServer";
        [ProtoMember(2), DefaultValue((byte)1)] public byte ServerID { get; set; } = 1;
        [ProtoMember(3)] public byte OnClusterID { get; set; }
        [ProtoMember(4), DefaultValue("127.0.0.1")] public string GameIPAddress { get; set; } = "127.0.0.1";
        [ProtoMember(5), DefaultValue((ushort)27018)] public ushort GamePort { get; set; } = 27018;
        [ProtoMember(6), DefaultValue(ServerType.SyncedSectored)] public ServerType SectorType { get; set; } = ServerType.SyncedSectored;
        [ProtoMember(7)] public ushort SelectedConfigGroup { get; set; }
        [ProtoMember(8), DefaultValue("XYZ")] public string ServerAbbreviation { get; set; } = "XYZ";
        [ProtoMember(9), DefaultValue(0)] public byte LobbyServerID { get; set; } = 0;
        [ProtoMember(10), DefaultValue("")] public string PlayerEventScript { get; set; } = "";
        [ProtoMember(11)] public byte SyncGroup { get; set; }
    }
}
