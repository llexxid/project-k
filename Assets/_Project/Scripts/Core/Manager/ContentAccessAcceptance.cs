#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using KingdomIdle.Balance;
using KingdomIdle.UGUI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Protocol.Message.Dto;
using UnityEngine;

namespace Scripts.Core.Manager
{
    public static class ContentAccessAcceptance
    {
        private static void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
        }

        public static void Run()
        {
            CheckManifest();
            var ok = ContentAccessResult.Read(new JObject { ["RequiredContentVersion"] = "catalog-a" });
            Check(ok.Allowed && ok.RequiredContentVersion == "catalog-a", "access query");
            foreach (var malformed in new[] { null, new JObject(), new JObject { ["ErrorCode"] = "1100" },
                         new JObject { ["ErrorCode"] = 1102 }, new JObject { ["RequiredContentVersion"] = 99 } })
            {
                var r = ContentAccessResult.Read(malformed);
                Check(!r.Allowed && !r.Terminal, "unavailable is not an exit signal");
            }
            var closed = ContentAccessResult.Read(new JObject { ["ErrorCode"] = 1100, ["Message"] = "점검 안내", ["ExpectedEndUtc"] = 1800000000 });
            Check(closed.Terminal && closed.DisplayMessage.Contains("점검 안내") && closed.DisplayMessage.Contains("예상 종료"), "maintenance");
            Check(ContentAccessResult.Read(new JObject { ["ErrorCode"] = 1101 }).Terminal, "incompatible content");
            Check(!NetworkManager.CheckDue(false,false,false,29.99,30) && NetworkManager.CheckDue(false,false,false,30,30) &&
                NetworkManager.CheckDue(false,false,true,1,30) && !NetworkManager.CheckDue(false,true,true,40,30) &&
                !NetworkManager.CheckDue(true,false,true,40,30), "idle boundary, resume and single flight");
            var request = new JObject { ["SessionID"] = "session", ["RequestId"] = "saved", ["Commands"] = new JArray(1,2) };
            var wire = NetworkManager.WirePayload(request, "v2");
            Check((string)wire["ContentVersion"] == "v2" && wire.Remove("ContentVersion") && JToken.DeepEquals(request,wire), "wire envelope");
        }

        private static void CheckManifest()
        {
            string version = Guid.NewGuid().ToString("N"), hash = new string('a', 32);
            int[] ids = { 0, 2 };
            var manifest = new JObject { ["contentVersion"] = version, ["catalogHash"] = hash, ["mageIds"] = new JArray(ids) };
            Check(ContentVersion.Read(manifest.ToString(), hash, ids) == version, "current manifest");
            void Reject(string actualHash, JArray roster, string contentVersion)
            {
                manifest["mageIds"] = roster;
                manifest["contentVersion"] = contentVersion;
                try { ContentVersion.Read(manifest.ToString(), actualHash, ids); }
                catch (RemoteContentStartupException) { return; }
                throw new InvalidOperationException("Accepted stale or invalid manifest " + manifest);
            }
            Reject(new string('b', 32), new JArray(ids), version);
            Reject(hash, new JArray(2, 0), version);
            Reject(hash, new JArray(0, 0), version);
            Reject(hash, new JArray(0, "2"), version);
            Reject(hash, new JArray(), version);
            Reject(hash, new JArray(ids), Guid.Empty.ToString("N"));
        }

        // 빈 Play Mode에서만 실행. 실계정, 인증 컨텍스트, 네트워크 전송은 사용하지 않는다.
        public static object RunIsolated()
        {
            Run();
            var journalField = typeof(EconomyBatchProgression).GetField("_journal", BindingFlags.NonPublic | BindingFlags.Static);
            Check(Application.isPlaying && !NetworkManager.ContentStopped && !LocalProgression.IsReady &&
                journalField.GetValue(null) == null && NetworkManager.Instance == null && UIManager.Instance == null &&
                StageManager.Instance == null, "empty signed-out Play Mode required");
            string id = Guid.NewGuid().ToString("N");
            string path = Path.Combine(Path.GetTempPath(),"gate-"+id+".json");
            var root = new GameObject("GateAcceptance");
            root.SetActive(false);
            float scale = Time.timeScale;
            try
            {
                var network = root.AddComponent<NetworkManager>();
                NetworkManager.Instance = network;
                object Invoke(string method, params object[] args) =>
                    typeof(NetworkManager).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(network, args);
                int errors=0, sent=0;
                void Reject(int code) => Invoke("ContentRejected", new JObject { ["ErrorCode"] = code },
                    (Action<PlayFab.PlayFabError>)(_ => errors++), "OnEconomyBatch");
                Reject(1100);
                Check(errors==1 && !NetworkManager.ContentStopped,"before entry");
                typeof(NetworkManager).GetProperty(nameof(NetworkManager.LoginState)).SetValue(network,GameLoginState.Ready);
                Reject(1102);
                Check(errors==2 && network.IsGameDataReady,"lookup outage");
                var journal = new EconomyInputJournal(path,id);
                var data = journal.Data;
                data.Generation = 1; data.NextInputSequence = 16;
                var batch = data.InFlight = new OnEconomyBatchRequestDTO
                { RequestId=id, Generation=1, Sequence=1, ExpectedEconomyRevision=1, AppliedRewardEpoch=1, Commands=new() };
                for(int i=0;i<15;i++)
                {
                    var command = new EconomyCommandDTO { Kind=EconomyCommandKind.GoldAttack, ExpectedLevel=i, Mode=1, CountLimit=1, SpendLimit=50 };
                    if(i<10) batch.Commands.Add(command);
                    (i<10 ? data.InFlightInputs : data.Inputs).Add(new EconomyInput { Sequence=i+1, Command=command });
                }
                EconomyInputJournal.Validate(data,id);
                string original = JsonConvert.SerializeObject(data);
                string hash = EconomyInputJournal.Hash(batch);
                var wire = NetworkManager.WirePayload(batch,"new-version");
                Check(wire.Remove("ContentVersion") && JToken.DeepEquals(wire,JObject.FromObject(batch)), "unchanged request");
                journal.Changed();
                journalField.SetValue(null,journal);
                Reject(1100);
                Reject(1101);
                Check(NetworkManager.ContentStopped && !network.IsGameDataReady && Time.timeScale==0 && errors==2,"terminal beats retry");
                Time.timeScale = 1;
                Invoke("OnApplicationPause",true);
                Invoke("OnApplicationPause",false);
                Invoke("EnqueueCall","blocked",(Action)(()=>sent++),null);
                Invoke("Update");
                EconomyBatchProgression.Pump();
                Check(Time.timeScale==0 && sent==0 && EconomyBatchProgression.TryQueueGold(true,1,null,out _) == EconomyInputStatus.NotReady,"no send, input or resume");
                var reopened = new EconomyInputJournal(path,id).Data;
                Check(original==JsonConvert.SerializeObject(reopened) && hash==EconomyInputJournal.Hash(reopened.InFlight),
                    "ten pending confirmations and five unsubmitted inputs preserved");
                return new { sent, errors, waiting = reopened.InFlight.Commands.Count, queued = reopened.Inputs.Count };
            }
            finally
            {
                journalField.SetValue(null,null);
                NetworkManager.Instance = null;
                UnityEngine.Object.DestroyImmediate(root);
                typeof(NetworkManager).GetProperty(nameof(NetworkManager.ContentStopped)).SetValue(null,false);
                Time.timeScale = scale;
                foreach (var file in new[]{path,path+".tmp",path+".bak"}) if(File.Exists(file)) File.Delete(file);
            }
        }
    }
}
#endif
