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
Console.WriteLine($"PASS: {tests} .NET protocol checks.");
