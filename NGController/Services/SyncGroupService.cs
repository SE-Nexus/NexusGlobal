using NexusAPI.ConfigAPI;
using NGController.Configs;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace NGController.Services
{
    /// <summary>
    /// Finds the sync group of each server.
    /// </summary>
    public class SyncGroupService
    {
        private readonly ControllerConfigService _configs;

        // The group each running server was given when it asked for its configs. A server keeps that group until it
        // restarts, so its saves must not move to another group when the config is edited while it is running.
        private readonly ConcurrentDictionary<byte, byte> _activeGroups = new ConcurrentDictionary<byte, byte>();

        public SyncGroupService(ControllerConfigService configs)
        {
            _configs = configs;
        }

        /// <summary>The group the server is running in, or its configured group if it has not asked for configs yet.</summary>
        public byte GetGroup(byte serverID)
        {
            return _activeGroups.TryGetValue(serverID, out byte group) ? group : GetConfiguredGroup(serverID);
        }

        /// <summary>Call when a server is sent its configs.</summary>
        public void SetActiveGroup(byte serverID)
        {
            _activeGroups[serverID] = GetConfiguredGroup(serverID);
        }

        /// <summary>Every group in use, always including group 0.</summary>
        public List<byte> GetConfiguredGroups()
        {
            return _configs.MainConfigs.ConfiguredServers.Select(x => GetConfiguredGroup(x.ServerID))
                .Concat(_configs.MainConfigs.ConfiguredClusters.Select(x => x.SyncGroup))
                .Append((byte)0).Distinct().OrderBy(x => x).ToList();
        }

        private byte GetConfiguredGroup(byte serverID)
        {
            if (!_configs.TryGetServer(serverID, out Server server))
                return 0;

            return SyncGroups.GetGroup(server.Serializable, _configs.MainConfigs.ConfiguredClusters.Select(x => x.Serializable));
        }
    }
}
