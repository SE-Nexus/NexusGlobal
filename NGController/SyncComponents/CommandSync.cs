using NexusAPI.Messages;
using NexusAPI.Networking;
using NGController.Services;
using NLog;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace NGController.SyncComponents
{
    public class CommandSync : ControllerServiceAPI
    {
        private static readonly Logger Log = LogManager.GetCurrentClassLogger();

        // One queue per sync group. The sender is lost once a message is packed into a CommandQueueRequest, so servers
        // cannot filter replayed messages themselves.
        private static readonly ConcurrentDictionary<byte, ConcurrentQueue<Msg>> groupMsgs = new ConcurrentDictionary<byte, ConcurrentQueue<Msg>>();
        private readonly SyncGroupService _syncGroups;


        public CommandSync(SyncGroupService syncGroups)
        {
            _syncGroups = syncGroups;
        }

        public static ConcurrentQueue<Msg> GetQueue(byte syncGroup)
        {
            return groupMsgs.GetOrAdd(syncGroup, x => new ConcurrentQueue<Msg>());
        }

        public override void StartNetworking()
        {
            NetSubscriber.TrySubscribe(NexusAPI.Structures.MessageType.IdentitySync, ReceivedMsg);
            NetSubscriber.TrySubscribe(NexusAPI.Structures.MessageType.FactionSync, ReceivedMsg);
            NetSubscriber.TrySubscribe(NexusAPI.Structures.MessageType.EconSync, ReceivedMsg);
            NetSubscriber.TrySubscribe(NexusAPI.Structures.MessageType.ReputationSync, ReceivedMsg);
            NetSubscriber.TrySubscribe(NexusAPI.Structures.MessageType.ProgressionSync, ReceivedMsg);
            NetRequestReply.TrySubscribe(NexusAPI.Structures.DirectMsgType.CommandQueueRequest, Received);

            Log.Info("STARTED COMMAND SYNC");
            base.StartNetworking();
        }

        private async Task<bool> Received(Msg Received)
        {

            Log.Info($"Received command request");
            if (!Received.GetMessage(out CommandQueueRequest msg))
                return false;


            List<Msg> msgs = new List<Msg>();
            foreach(var item in GetQueue(_syncGroups.GetGroup(Received.fromServer)))
            {
                msgs.Add(item);
            }

            Log.Info($"Sending {msgs.Count} messages to {Received.fromServer}");
            msg.msgQueue = msgs;
            Received.UpdateMessageData(msg);
            return true;
        }

        private void ReceivedMsg(Msg Received)
        {
            GetQueue(_syncGroups.GetGroup(Received.fromServer)).Enqueue(Received);
            Log.Info($"queuing message {Received.GetType()}");
        }

        






    }
}
