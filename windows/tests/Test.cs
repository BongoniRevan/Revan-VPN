using System; using System.Diagnostics; using System.Net; using System.Threading; using System.IO; using System.Collections.Generic;
namespace RevanVpn {
class LinuxTunnel : ITunnel {
  static string Sh(string c){ var p=Process.Start(new ProcessStartInfo("bash","-c \""+c.Replace("\"","\\\"")+"\""){UseShellExecute=false,RedirectStandardOutput=true}); var o=p.StandardOutput.ReadToEnd(); p.WaitForExit(); if(p.ExitCode!=0) throw new Exception(c+" -> "+p.ExitCode); return o; }
  public void Up(string config){
    File.WriteAllText("/tmp/c.conf", config.Replace("\r",""));
    Sh("ip link del rv 2>/dev/null; wireguard-go rv >/dev/null 2>&1; grep -vE '^(Address|DNS|MTU)' /tmp/c.conf > /tmp/c2.conf; wg setconf rv /tmp/c2.conf; ip addr add 10.8.0.3/32 dev rv; ip link set rv mtu 1280 up; for r in $(wg show rv allowed-ips | cut -f2); do case $r in *:*) ;; *) ip route add $r dev rv;; esac; done");
  }
  public void SetEndpoint(string k, IPEndPoint e){ Sh("wg set rv peer "+k+" endpoint "+e); }
  public long[] Traffic(){ var p=Sh("wg show rv transfer").Trim().Split('\t'); return new[]{long.Parse(p[1]),long.Parse(p[2])}; }
  public void Down(){ Sh("ip link del rv 2>/dev/null; true"); }
}
static class T { static int Main(string[] a){
  var ex=Setup.EverythingExcept(IPAddress.Parse("203.0.113.7")); Console.WriteLine(ex.Count+" "+string.Join(",",ex));
  foreach(var bad in new[]{"","hi","[Interface]\nPrivateKey = abc\n"}) try{Setup.Parse(bad);Console.WriteLine("BAD accepted");return 1;}catch(FormatException){}
  var s=Setup.Parse(File.ReadAllText(a[0])); var e=new Engine(new LinuxTunnel()); var t0=DateTime.UtcNow; string last="";
  e.Failed=m=>Console.WriteLine("FAILED "+m);
  e.Changed=()=>{var n=e.State+(e.UsingWeb?" web":" fast"); if(n!=last){last=n;Console.WriteLine((DateTime.UtcNow-t0).TotalSeconds.ToString("0.0")+"s "+n);}};
  e.Connect(s,(Mode)Enum.Parse(typeof(Mode),a[1]));
  while(!File.Exists("/tmp/stop")) Thread.Sleep(200);
  Console.WriteLine("traffic "+e.Received+" "+e.Sent); e.Disconnect(); Console.WriteLine("done"); return 0; } } }
