using ICTC.WifiConnect;
int tests=0;
void Check(bool v){if(!v)throw new Exception("Test failed");tests++;}
void Reject(string s,string p){try{Protocol.Encode(s,p);throw new Exception("Expected invalid");}catch(ArgumentException){tests++;}}
Check(Convert.ToHexString(Protocol.Encode("ICTC Test","12345&<>!?"))=="494357430101090A4943544320546573743132333435263C3E213F");
Check(Protocol.WifiQrPayload("ICTC Test","12345&<>!?")=="WIFI:T:WPA;S:ICTC Test;P:12345&<>!?;;");
Check(Protocol.WifiQrPayload("a\\b;c\"d",",e:f;x\\1z")=="WIFI:T:WPA;S:a\\\\b\\;c\\\"d;P:\\,e\\:f\\;x\\\\1z;;");
Check(Protocol.Encode("Đất Thủ","abcdefgh")[6]==12);
Check(Protocol.Encode(new string('a',32),new string('x',63)).Length==103);
var round=Protocol.Decode(Protocol.Encode("Đất Thủ","abcdefgh"));Check(round.Ssid=="Đất Thủ"&&round.Pass=="abcdefgh");
Check(Protocol.Decode(Protocol.Encode("ICTC Test","12345&<>!?")).Ssid=="ICTC Test");
foreach(byte[] bad in new[]{new byte[0],new byte[]{73,67,87,67,1,1,1,8},new byte[]{73,67,87,67,2,1,1,8}}){try{Protocol.Decode(bad);throw new Exception();}catch(ArgumentException){tests++;}}
Check(Protocol.Ack(2).Length==6&&Protocol.Ack(2)[5]==2);
Reject("","abcdefgh");Reject(new string('a',33),"abcdefgh");Reject("a","1234567");Reject("a",new string('x',64));Reject("a\n","abcdefgh");Reject("a","abcd\n123");
try{Protocol.WifiQrPayload("","abcdefgh");throw new Exception();}catch(ArgumentException){tests++;}
try{Protocol.WifiQrPayload("a","1234567");throw new Exception();}catch(ArgumentException){tests++;}
for(byte n=0;n<4;n++)Check(Protocol.ReadStatus(new byte[]{73,67,87,67,1,n})==n);
foreach(byte[] a in new[]{new byte[0],new byte[]{73,67,87,67,1,9}}){try{Protocol.ReadStatus(a);throw new Exception();}catch(IOException){tests++;}}
// WifiAdvisorLogic unit tests
string sampleNetsh = """
SSID 1 : VNPT_Home
    BSSID 1                 : aa:bb:cc:dd:ee:01
         Signal             : 82%
         Radio type         : 802.11n
         Channel            : 6
    BSSID 2                 : aa:bb:cc:dd:ee:02
         Signal             : 64%
         Radio type         : 802.11ac
         Channel            : 36
SSID 2 : Neighbor_1
    BSSID 1                 : 11:22:33:44:55:01
         Signal             : 70%
         Radio type         : 802.11n
         Channel            : 6
SSID 3 : Neighbor_2
    BSSID 1                 : 11:22:33:44:55:02
         Signal             : 68%
         Radio type         : 802.11n
         Channel            : 6
""";
var parsed=WifiAdvisorLogic.ParseNetshBssids(sampleNetsh);
Check(parsed.Count==4);
Check(parsed[0].Ssid=="VNPT_Home"&&parsed[0].Channel==6&&parsed[0].Band=="2.4 GHz");
Check(parsed[1].Channel==36&&parsed[1].Band=="5 GHz");
var rec24=WifiAdvisorLogic.RecommendChannel(parsed,"2.4 GHz",6);
Check(rec24.SameChannelCount==3&&(rec24.RecommendedChannel==1||rec24.RecommendedChannel==11));
var rec5=WifiAdvisorLogic.RecommendChannel(parsed,"5 GHz",36);
Check(rec5.SameChannelCount==1&&rec5.RecommendedChannel!=36);
var latGood=WifiAdvisorLogic.ComputeLatencyStats(10,new long[]{2,3,2,3,2,3,2,3,2,3});
Check(latGood.LossRate==0&&latGood.JitterMs==1.0&&latGood.QualityLabel.Contains("Tốt"));
var latBad=WifiAdvisorLogic.ComputeLatencyStats(10,new long[]{5,45,8,60,12,70});
Check(latBad.LossRate>=0.39&&latBad.JitterMs>=30&&latBad.QualityLabel.Contains("Kém"));
var secGood=WifiAdvisorLogic.EvaluateSecurity(true,"WPA2-Personal","Public",true,true,true);
Check(secGood.PassedCount==5&&secGood.TotalCount==5);
var secBad=WifiAdvisorLogic.EvaluateSecurity(true,"Mở","Private",false,false,false);
Check(secBad.PassedCount==0);
Check(WifiAdvisorLogic.IsSafeInterfaceAlias("Wi-Fi"));
Check(!WifiAdvisorLogic.IsSafeInterfaceAlias("Wi-Fi'; calc.exe"));
Check(WifiAdvisorLogic.IsKnownSecureDns(new[]{"1.1.1.1"}));
Check(!WifiAdvisorLogic.IsKnownSecureDns(new[]{"192.168.1.1"}));
var diag=WifiAdvisorLogic.BuildRootCauseDiagnosis("VNPT_Home",42,"2.4 GHz",6,72,latBad,rec24);
Check(diag.Findings.Count>=4&&diag.RouterChecklist.Count==5);
Check(WifiAdvisorLogic.ClampProfilePosition(-3,5)==0&&WifiAdvisorLogic.ClampProfilePosition(9,5)==4);
var profiles=new[]{"Home_5G","Home_24G","Cafe_WiFi"};
var visible=new[]{("Home_24G",88),("Home_5G",54),("Unknown_Net",99)};
var byPriority=WifiAdvisorLogic.PickBestReconnectProfile(profiles,visible,preferStrongest:false);
Check(byPriority is not null&&byPriority.ProfileName=="Home_5G");
var byStrongest=WifiAdvisorLogic.PickBestReconnectProfile(profiles,visible,preferStrongest:true);
Check(byStrongest is not null&&byStrongest.ProfileName=="Home_24G"&&byStrongest.SignalPercent==88);
Console.WriteLine($"PASS: {tests} .NET protocol & Wi-Fi advisor checks.");
