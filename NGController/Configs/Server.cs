using NexusAPI.ConfigAPI;
using NexusAPI.Structures;
using NGController.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Xml.Serialization;

namespace NGController.Configs
{
    [System.Reflection.Obfuscation()]
    public class Server : SharedViewModel, IDataErrorInfo, ServerNet
    {
        public static event EventHandler<string> AnyServerValidationChanged; // true = has errors

        public const byte MaxServerId = 95;

        private ServerData _data = new ServerData();

        public Server()
        {
            
        }

        public ServerData Serializable => _data;

        public string Name 
        { 
            get => _data.Name; 
            set => SetValue(x => _data.Name = x, value); 
        }

        public byte ServerID 
        { 
            get => _data.ServerID; 
            set => SetValue(x => _data.ServerID = x, value); }

        public byte OnClusterID { 
            get => _data.OnClusterID; 
            set {
                SetValue(x => _data.OnClusterID = x, value);
                this.RefreshModel();
            }
        }

        public string GameIPAddress
        {
            get => _data.GameIPAddress; 
            set => SetValue(x => _data.GameIPAddress = x, value);
        }

        public ushort GamePort
        {
            get => _data.GamePort; 
            set => SetValue(x => _data.GamePort = x, value);
        }

        public ServerType SectorType
        {
            get => _data.SectorType;
            set
            {

                SetValue(x => _data.SectorType = x, value);

                if (SectorType != ServerType.SyncedSectored)
                    OnClusterID = 0;

                this.RefreshModel();
            }
        }

        public ushort SelectedConfigGroup
        {
            get => _data.SelectedConfigGroup; 
            set => SetValue(x => _data.SelectedConfigGroup = x, value);
        }

        public string ServerAbbreviation
        {
            get => _data.ServerAbbreviation; 
            set => SetValue(x => _data.ServerAbbreviation = x, value);
        }

        public string PlayerEventScript
        {
            get => _data.PlayerEventScript;
            set => SetValue(x => _data.PlayerEventScript = x, value);
        }   

        /// <summary>Only used when the server is not on a cluster. Sectored servers use their cluster's group.</summary>
        public byte SyncGroup
        {
            get => _data.SyncGroup;
            set => SetValue(x => _data.SyncGroup = x, value);
        }

        public byte LobbyServerID { get => GetLobbyID(); set => SetValue(x => _data.LobbyServerID = x, value); }

        public bool IsLobby => IsLobbyChecks();





        /* Discord crap */
        private ulong _DiscordGlobalChatID = 0;
        public ulong DiscordGlobalChatID { get => _DiscordGlobalChatID; set => SetValue(ref _DiscordGlobalChatID, value); }

        private ulong _DiscordAdminChatID = 0;
        public ulong DiscordAdminChatID { get => _DiscordAdminChatID; set => SetValue(ref _DiscordAdminChatID, value); }

        private string _DiscordCommandPrefixes = "!";
        public string DiscordCommandPrefixes { get => _DiscordCommandPrefixes; set => SetValue(ref _DiscordCommandPrefixes, value); }

        private bool IsServerThisLobby(Server server)
        {
            if (server.ServerID == ServerID || server.OnClusterID != 0 || server.LobbyServerID != ServerID)
                return false;

            return true;
        }

        private byte GetLobbyID()
        {

            if (OnClusterID != 0 && ControllerConfigService.Current != null)
            {
                return ControllerConfigService.Current.ConfiguredClusters.FirstOrDefault(x => x.ClusterID == OnClusterID)?.LobbyServerID ?? 0;
            }

            return _data.LobbyServerID;
        }

        public List<Server> GetPotentialLobbyCandidates()
        {
            return ControllerConfigService.Current.ConfiguredServers.Where(x => x.ServerID != ServerID && ((x.OnClusterID != 0 && x.IsLobby) || (x.OnClusterID == 0))).ToList();
        }

        public bool IsLobbyChecks()
        {
            bool isLobby = ControllerConfigService.Current.ConfiguredClusters.Any(x => x.LobbyServerID == ServerID) || ControllerConfigService.Current.ConfiguredServers.Any(x => IsServerThisLobby(x));
            if (isLobby)
                LobbyServerID = ServerID;

            return isLobby;
        }

        public bool IsClusterCheck()
        {
            return OnClusterID != 0;
        }



        [XmlIgnore]
        public bool isClusterChoiceRequired
        {
            get
            {
                if (SectorType == ServerType.SyncedNonSectored || SectorType == ServerType.NonSyncedNonSectored)
                {
                    if(OnClusterID != 0)
                        OnClusterID = 0;

                    return false;
                }

                return true;
            }
        }

        [XmlIgnore]
        public List<Server> LobbySelectionList => GetPotentialLobbyCandidates();

        [XmlIgnore]
        public ObservableCollection<Cluster> clusters { get { return ControllerConfigService.Current.ConfiguredClusters; } }

        [XmlIgnore]
        public bool IsCluster => IsClusterCheck();


        public string Error { get { return ""; } }

        public string this[string columnName] { get
            {
                string result = null;

                if (columnName == "ServerID")
                {
                    if (ServerID <= 1 || ServerID > MaxServerId || ControllerConfigService.Current.ConfiguredServers.Any(x => x != this && x.ServerID == ServerID))
                    {
                        result = "Please enter a valid unique ServerID! Min:2, Max:" + MaxServerId;

                        byte max = ControllerConfigService.Current.ConfiguredServers.Max(x => x.ServerID);
                        if (max < MaxServerId)
                            ServerID = (byte)(max + 1);
                    }
                      


                }

                if(columnName == "OnClusterID")
                {
                    if(isClusterChoiceRequired && OnClusterID == 0)
                        result = "Please Select Cluster!";
                }

                if (columnName == "SelectedConfigGroup")
                {
                    if (SelectedConfigGroup == 0)
                        result = "Need to configure config groups";
                }

                if(columnName == "LobbyServerID")
                {
                    if (LobbyServerID == 0)
                        result = "Lobby Server Needs Selection";
                }


                if (columnName == "OnClusterID")
                {
                    if (OnClusterID == 0 && SectorType == ServerType.SyncedSectored)
                        result = "Need Cluster Selection for Sectored Server";
                }



                if(result != null)
                {
                    AnyServerValidationChanged?.Invoke(this, result);
                }

                return result;
            } 
            
            
        }
    }
}
