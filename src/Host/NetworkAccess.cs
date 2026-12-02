using System.Net;
static class NetworkAccess
{
    public static System.Net.IPNetwork[] AllowedNetworks(bool local)
    {
        if(local)return [];
        var text=Environment.GetEnvironmentVariable("RN_ALLOWED_NETWORKS");
        if(string.IsNullOrWhiteSpace(text))throw new ArgumentException("开启局域网共享请配置 RN_ALLOWED_NETWORKS（公司网段 CIDR，逗号分隔）");
        return text.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Select(System.Net.IPNetwork.Parse).ToArray();
    }
    public static bool Allowed(IPAddress? ip,System.Net.IPNetwork[] networks)
    {
        if(ip==null)return false;
        if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
        return IPAddress.IsLoopback(ip)||networks.Any(n=>n.Contains(ip));
    }
}
