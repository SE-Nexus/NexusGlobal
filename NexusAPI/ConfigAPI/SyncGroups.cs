using NexusAPI.Structures;
using System.Collections.Generic;
using System.Linq;

namespace NexusAPI.ConfigAPI
{
    /// <summary>
    /// Rules for sync groups. Servers only share player data (identities, factions, reputation, economy, progression,
    /// roles, chat and respawns) with servers in the same group. Everything starts in group 0.
    /// </summary>
    public static class SyncGroups
    {
        public const byte ControllerID = 1;

        /// <summary>
        /// The group a server belongs to. A sectored server uses its cluster's group, any other server uses its own.
        /// </summary>
        public static byte GetGroup(ServerData server, IEnumerable<ClusterData> clusters)
        {
            if (server == null)
                return 0;

            if (server.OnClusterID == 0)
                return server.SyncGroup;

            return clusters?.FirstOrDefault(x => x.ClusterID == server.OnClusterID)?.SyncGroup ?? 0;
        }

        /// <summary>
        /// True for messages that must stay inside the sender's group. All other messages are network wide.
        /// </summary>
        public static bool IsGroupMessage(ushort channel)
        {
            switch ((MessageType)channel)
            {
                case MessageType.IdentitySync:
                case MessageType.FactionSync:
                case MessageType.ReputationSync:
                case MessageType.EconSync:
                case MessageType.ProgressionSync:
                case MessageType.RoleSync:
                case MessageType.ChatSync:
                case MessageType.RespawnLocationSync:
                case MessageType.NexusLaserAntenna:
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Whether a server in <paramref name="thisGroup"/> should process a message sent by a server in
        /// <paramref name="senderGroup"/>. Messages from the controller always pass.
        /// </summary>
        public static bool ShouldProcess(ushort channel, byte fromServer, byte senderGroup, byte thisGroup)
        {
            return fromServer == ControllerID || senderGroup == thisGroup || !IsGroupMessage(channel);
        }
    }
}
