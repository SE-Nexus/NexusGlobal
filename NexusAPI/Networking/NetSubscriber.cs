using NetMQ;
using NetMQ.Sockets;
using NexusAPI.Structures;
using NLog;
using System;
using System.Collections.Generic;

namespace NexusAPI.Networking
{
    public class NetSubscriber : IDisposable
    {
        private static readonly Logger log = LogManager.GetCurrentClassLogger();
        private static Dictionary<ushort, Action<Msg>> ActionHandler = new Dictionary<ushort, Action<Msg>>();




        private string tcpIP;
        private static SubscriberSocket subscriber;
        private NetMQPoller poller;
        private static byte thisID;
        public static bool debug { get; private set; } = false;
        private static string encryptionKey = string.Empty;
        private static bool isEncrypted = false;

        /// <summary>
        /// Optional check run on every incoming message. Messages it returns false for are dropped. The controller leaves
        /// this empty, as it needs the messages of every sync group.
        /// </summary>
        public static Func<Msg, bool> MessageFilter { get; set; }

        public NetSubscriber(string IP, ushort subscriberPort, byte thisServerID) 
        {
            thisID = thisServerID;
            tcpIP = $">tcp://{IP}:{subscriberPort}";

            //Remove static property
            if(subscriber != null)
            {
                subscriber.Close();
            }

            InitializeSubscriber();
        }


        private void InitializeSubscriber()
        {

            subscriber = new SubscriberSocket(tcpIP);
            subscriber.Options.Linger = TimeSpan.FromSeconds(5);
            subscriber.Options.ReceiveHighWatermark = 1000;
            subscriber.ReceiveReady += Subscriber_ReceiveReady;

            poller = new NetMQPoller
            {
                subscriber
            };

            poller.RunAsync();


        }


        public static void SetDebug(bool value)
        {
            debug = value;
        }

        /// <summary>
        /// Set the encryption key for decrypting received messages
        /// </summary>
        /// <param name="encryptionKeyGuid">GUID format encryption key</param>
        public static void SetEncryptionKey(string encryptionKeyGuid)
        {
            if (string.IsNullOrWhiteSpace(encryptionKeyGuid))
            {
                log.Warn("Encryption key is empty or null. Encrypted messages cannot be decrypted.");
                isEncrypted = false;
                return;
            }

            encryptionKey = encryptionKeyGuid;
            isEncrypted = true;
            log.Info("Network encryption enabled for subscriber");
        }

        /// <summary>
        /// Get the current encryption key (used internally for message decryption)
        /// </summary>
        /// <returns>Encryption key GUID string or empty if not set</returns>
        public static string GetEncryptionKey()
        {
            return encryptionKey;
        }

        private void Subscriber_ReceiveReady(object sender, NetMQ.NetMQSocketEventArgs e)
        {
            NetMQMessage Received = e.Socket.ReceiveMultipartMessage();


            if (!Msg.TryGetUnderlyingMessage(Received, out Msg msg))
                return;

            //Attempt to get the associated action
            if (!ActionHandler.TryGetValue(msg.PublishChannel, out Action<Msg> action))
            {
                log.Error($"Message from ID {msg.fromServer} with channel {msg.PublishChannel} isnt subscribed!");
                return;
            }


            try
            {
                //Invoke action
                if (msg.fromServer == thisID)
                    return;

                if (MessageFilter != null && !MessageFilter(msg))
                    return;

                action.Invoke(msg);

            }catch(Exception ex)
            {
                log.Error(ex);
            }
        }


        /* Subscription message methods */
        #region Subscriptions

        public static bool TrySubscribe(MessageType channel, Action<Msg> actionMsg)
        {
            return TrySubscribe((ushort)channel, actionMsg);
        }

        public static bool TrySubscribe(ushort channel, Action<Msg> actionMsg) 
        {
            if (actionMsg is null)
                return false;


            try
            {

                if (!ActionHandler.TryGetValue(channel, out Action<Msg> value))
                {
                    ActionHandler.Add(channel, actionMsg);
                }
                else
                {
                    value += actionMsg;
                    log.Warn("There are more than one actions assigned to this channel! Is this intended?");
                }


                //Subscribe to net event
                netSubscribe(channel);

            }catch(Exception ex)
            {
                log.Fatal(ex, $"Failed to subscribe to channel {channel}!");
                return false;
            }


            return true;
        }

        private static void netSubscribe(ushort channelID)
        {
            /*  We need to subscribe to the channel with toServer. This could be all servers or single server.
             * 
             * 
             */

            byte[] thisServerTopic = new byte[3]; //This specific servers channel
            byte[] AllServerTopic = new byte[3]; //ToAll channel

            thisServerTopic[0] = thisID;
            AllServerTopic[0] = 0;

            byte[] channel = BitConverter.GetBytes(channelID);
            thisServerTopic[1] = channel[0];
            thisServerTopic[2] = channel[1];

            AllServerTopic[1] = channel[0];
            AllServerTopic[2] = channel[1];



            subscriber.Subscribe(thisServerTopic);
            subscriber.Subscribe(AllServerTopic);
        }

        #endregion


        public static bool tryUnsubscribe(MessageType channel, Action<Msg> action)
        {
            return tryUnsubscribe((ushort)channel, action);
        }

        public static bool tryUnsubscribe(ushort channel, Action<Msg> action)
        {

            if(!ActionHandler.TryGetValue(channel, out Action<Msg> subscriptions))
            {
                log.Fatal("Cannont unsubscribe from a channel that isnt subscribed");
                return false;
            }


            var invocationList = subscriptions.GetInvocationList();
            
            if(invocationList.Length > 1)
            {
                //Remove the action from the combined actions
                subscriptions -= action;
            }
            else
            {
                ActionHandler.Remove(channel);
            }


            return true;
        }

        public static bool tryUnsubscribeAll(MessageType channel)
        {
            return tryUnsubscribeAll((ushort)channel);
        }

        public static bool tryUnsubscribeAll(ushort channel)
        {
            if (!ActionHandler.TryGetValue(channel, out Action<Msg> subscriptions))
            {
                log.Fatal("Cannont unsubscribe from a channel that isnt subscribed");
                return false;
            }

            ActionHandler.Remove(channel);

            return true;
        }

        public static bool tryProcessMsg(Msg msg)
        {
            if (msg == null)
                return false;

            if (!ActionHandler.TryGetValue(msg.PublishChannel, out Action<Msg> action))
                return false;



            try
            {

                action.Invoke(msg);
            }catch(Exception ex)
            {
                log.Fatal($"Faild to process msg {msg.GetType()}! \n {ex.ToString()}");
                return false;
            }

            return true;
        }





        public void Dispose()
        {
            //Poller needs to stop and be disposed of first before the socket
            subscriber.ReceiveReady -= Subscriber_ReceiveReady;
            poller.RemoveAndDispose(subscriber);
        }
    }
}
