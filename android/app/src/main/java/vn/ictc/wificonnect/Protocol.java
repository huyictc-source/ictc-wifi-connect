package vn.ictc.wificonnect;
import java.io.*;
import java.nio.*;
import java.nio.charset.*;
import java.util.Arrays;
import java.util.UUID;

final class Protocol {
 static final UUID SERVICE_ID = UUID.fromString("928a7d42-68be-4d29-9ee0-4a0c1bc0c631");
 static final byte[] MAGIC = {73,67,87,67};
 // Session-only QR payload of the last accepted credential; cleared when receiving stops.
 static volatile String lastQrPayload;
 static final class Credential {
  final String ssid;
  final String password;
  Credential(String s, String p) {ssid=s;password=p;}
 }
 static Credential read(InputStream in) throws IOException {
  DataInputStream d = new DataInputStream(in);
  byte[] header=new byte[8], ssid=null, secret=null;
  try {
   d.readFully(header);
   if(header[0]!=73||header[1]!=67||header[2]!=87||header[3]!=67||header[4]!=1||header[5]!=1)
     throw new IOException("Invalid frame");
   int s=Byte.toUnsignedInt(header[6]), p=Byte.toUnsignedInt(header[7]);
   if(s<1||s>32||p<8||p>63) throw new IOException("Invalid lengths");
   ssid=new byte[s];secret=new byte[p];d.readFully(ssid);d.readFully(secret);
   for(byte b:secret) if(b<32||b>126)throw new IOException("Invalid credential");
   String name=StandardCharsets.UTF_8.newDecoder().onMalformedInput(CodingErrorAction.REPORT).onUnmappableCharacter(CodingErrorAction.REPORT).decode(ByteBuffer.wrap(ssid)).toString();
   if(name.codePoints().anyMatch(Character::isISOControl))throw new IOException("Invalid SSID");
   return new Credential(name,new String(secret, StandardCharsets.US_ASCII));
  } finally {
   Arrays.fill(header,(byte)0);
   if(ssid!=null)Arrays.fill(ssid,(byte)0);
   if(secret!=null)Arrays.fill(secret,(byte)0);
  }
 }
 static void reply(OutputStream out,int status)throws IOException{
  if(status<0||status>3)throw new IOException("Invalid status");
  out.write(new byte[]{73,67,87,67,1,(byte)status});out.flush();
 }
 // Reverse path: phone builds the same validated frame Windows can decode.
 static byte[] encode(String ssid,String password){
  byte[] s=ssid==null?null:ssid.getBytes(StandardCharsets.UTF_8);
  if(s==null||s.length<1||s.length>32||ssid.codePoints().anyMatch(Character::isISOControl))
    throw new IllegalArgumentException("Invalid SSID");
  if(password==null||password.length()<8||password.length()>63||!password.chars().allMatch(c->c>=32&&c<=126))
    throw new IllegalArgumentException("Invalid password");
  byte[] p=password.getBytes(StandardCharsets.US_ASCII);
  byte[] frame=new byte[8+s.length+p.length];
  frame[0]=73;frame[1]=67;frame[2]=87;frame[3]=67;frame[4]=1;frame[5]=1;
  frame[6]=(byte)s.length;frame[7]=(byte)p.length;
  System.arraycopy(s,0,frame,8,s.length);System.arraycopy(p,0,frame,8+s.length,p.length);
  Arrays.fill(s,(byte)0);Arrays.fill(p,(byte)0);
  return frame;
 }
 static byte readAck(InputStream in) throws IOException {
  byte[] ack=new byte[6];
  DataInputStream d=new DataInputStream(in);
  d.readFully(ack);
  if(ack[0]!=73||ack[1]!=67||ack[2]!=87||ack[3]!=67||ack[4]!=1||ack[5]<0||ack[5]>3)
    throw new IOException("Invalid ack");
  return ack[5];
 }
 static String wifiQr(String ssid,String password){
  byte[] s=ssid==null?null:ssid.getBytes(StandardCharsets.UTF_8);
  if(s==null||s.length<1||s.length>32||ssid.codePoints().anyMatch(Character::isISOControl))
    throw new IllegalArgumentException("Invalid SSID");
  if(password==null||password.length()<8||password.length()>63||!password.chars().allMatch(c->c>=32&&c<=126))
    throw new IllegalArgumentException("Invalid password");
  return "WIFI:T:WPA;S:"+escape(ssid)+";P:"+escape(password)+";;";
 }
 static String escape(String value){
  StringBuilder b=new StringBuilder(value.length()+8);
  for(int i=0;i<value.length();i++){
   char c=value.charAt(i);
   if(c=='\\'||c==';'||c==','||c==':'||c=='"')b.append('\\');
   b.append(c);
  }
  return b.toString();
 }
}
