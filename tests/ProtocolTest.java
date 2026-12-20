package vn.ictc.wificonnect;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.util.*;
public final class ProtocolTest {
 static int passed=0;
 static byte[] packet(byte[] ssid,byte[] key) {
  byte[] p=new byte[8+ssid.length+key.length];
  System.arraycopy(new byte[]{73,67,87,67,1,1,(byte)ssid.length,(byte)key.length},0,p,0,8);
  System.arraycopy(ssid,0,p,8,ssid.length);System.arraycopy(key,0,p,8+ssid.length,key.length);
  return p;
 }
 static byte[] packet(String ssid,String key){return packet(ssid.getBytes(StandardCharsets.UTF_8),key.getBytes(StandardCharsets.US_ASCII));}
 static void check(boolean v){if(!v)throw new AssertionError("Test failed");passed++;}
 static void rejects(byte[] p){try{Protocol.read(new ByteArrayInputStream(p));throw new AssertionError("Should reject");}catch(IOException expected){passed++;}}
 public static void main(String[] args)throws Exception{
  byte[] golden=HexFormat.of().parseHex("494357430101090a4943544320546573743132333435263c3e213f");
  var c=Protocol.read(new ByteArrayInputStream(golden));check(c.ssid.equals("ICTC Test")&&c.password.equals("12345&<>!?"));
  byte[] unicode=packet("Đất Thủ","abcdefgh");c=Protocol.read(new ByteArrayInputStream(unicode));check(c.ssid.equals("Đất Thủ")&&c.password.equals("abcdefgh"));
  check(Protocol.wifiQr("ICTC Test","12345&<>!?").equals("WIFI:T:WPA;S:ICTC Test;P:12345&<>!?;;"));
  check(Protocol.wifiQr("a\\b;c\"d",",e:f;x\\1z").equals("WIFI:T:WPA;S:a\\\\b\\;c\\\"d;P:\\,e\\:f\\;x\\\\1z;;"));
  try{Protocol.wifiQr("","abcdefgh");throw new AssertionError("Should reject");}catch(IllegalArgumentException expected){passed++;}
  try{Protocol.wifiQr("a","1234567");throw new AssertionError("Should reject");}catch(IllegalArgumentException expected){passed++;}
  byte[] frame=Protocol.encode("ICTC Test","12345&<>!?");
  check(Arrays.equals(frame,golden));
  check(Protocol.encode("Đất Thủ","abcdefgh").length==8+10+8);
  try{Protocol.encode("","abcdefgh");throw new AssertionError("Should reject");}catch(IllegalArgumentException expected){passed++;}
  try{Protocol.encode("a","1234567");throw new AssertionError("Should reject");}catch(IllegalArgumentException expected){passed++;}
  for(int st=0;st<4;st++)check(Protocol.readAck(new ByteArrayInputStream(new byte[]{73,67,87,67,1,(byte)st}))==st);
  try{Protocol.readAck(new ByteArrayInputStream(new byte[]{73,67,87,67,1,9}));throw new AssertionError("Should reject");}catch(IOException expected){passed++;}
  c=Protocol.read(new ByteArrayInputStream(packet("a".repeat(32),"A".repeat(63))));check(c.ssid.length()==32&&c.password.length()==63);
  rejects(packet("","abcdefgh"));rejects(packet("a".repeat(33),"abcdefgh"));rejects(packet("a","1234567"));rejects(packet("a","a".repeat(64)));
  rejects(packet("test","abcd\n123"));rejects(packet("test\n","abcdefgh"));rejects(packet(new byte[]{(byte)0xc0,(byte)0x80},"abcdefgh".getBytes(StandardCharsets.US_ASCII)));
  byte[] malformed=golden.clone();malformed[0]=0;rejects(malformed);malformed=golden.clone();malformed[4]=3;rejects(malformed);malformed=golden.clone();malformed[5]=2;rejects(malformed);
  for(int n=0;n<golden.length;n++)rejects(Arrays.copyOf(golden,n));
  for(int status=0;status<4;status++){ByteArrayOutputStream out=new ByteArrayOutputStream();Protocol.reply(out,status);check(Arrays.equals(out.toByteArray(),new byte[]{73,67,87,67,1,(byte)status}));}
  try{Protocol.reply(new ByteArrayOutputStream(),8);throw new AssertionError();}catch(IOException expected){passed++;}
  System.out.println("PASS: "+passed+" protocol checks (JVM; no Android/Bluetooth hardware).");
 }
}
