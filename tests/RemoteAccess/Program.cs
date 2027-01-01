using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace RemoteAccess.Checks;

internal static class Program
{
    private static int checkedCases;
    private static void Equal<T>(T expected, T actual)
    {
        checkedCases++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"Check {checkedCases} failed: expected {expected}, got {actual}.");
    }
    private static ApolloGate Gate(string? remote)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Apollo:Url"]="http://localhost:5050", ["Apollo:InternalUrl"]="http://127.0.0.1:5050", ["Apollo:RemoteUrl"]=remote
        }).Build();
        return new(new("test-app", "Test", "", ""), configuration, NullLogger<ApolloGate>.Instance);
    }
    private static void Main()
    {
        var gate=Gate("https://apollo.example.ts.net/");
        foreach(var host in new[]{"localhost:5080", "127.0.0.1:5080", "[::1]:5080"}) Equal("http://localhost:5050",gate.UrlFor(new(host)));
        Equal("https://apollo.example.ts.net",gate.UrlFor(new("apollo.example.ts.net:8451")));
        Equal("http://localhost:5050",gate.Url);
        foreach(var invalid in new string?[]{null,"http://apollo.example.ts.net","https://user:password@apollo.example.ts.net","https://apollo.example.ts.net/path","https://apollo.example.ts.net?other=1","https://localhost:443"})
            Equal("http://localhost:5050",Gate(invalid).UrlFor(new("apollo.example.ts.net:8451")));
        foreach(var sample in new[]{
            (Host:"apollo.example.ts.net:8451",Ip:"127.0.0.1",Identity:true,Expected:true),
            (Host:"apollo.example.ts.net:8451",Ip:"::1",Identity:true,Expected:true),
            (Host:"apollo.example.ts.net",Ip:"127.0.0.1",Identity:true,Expected:false),
            (Host:"other.example:8451",Ip:"127.0.0.1",Identity:true,Expected:false),
            (Host:"apollo.example.ts.net:8451",Ip:"192.168.1.10",Identity:true,Expected:false),
            (Host:"apollo.example.ts.net:8451",Ip:"127.0.0.1",Identity:false,Expected:false)})
        {
            var context=new DefaultHttpContext();context.Request.Host=new(sample.Host);context.Connection.RemoteIpAddress=IPAddress.Parse(sample.Ip);
            context.Request.Headers["X-Forwarded-Host"]="apollo.example.ts.net:8451";
            if(sample.Identity)context.Request.Headers["Tailscale-User-Login"]="test@example.com";
            Equal(sample.Expected,SuiteProxy.IsTrustedRequest(context,"https://apollo.example.ts.net:8451"));
            Equal(false,SuiteProxy.IsTrustedRequest(context,null));
        }
        Console.WriteLine($"Remote access: {checkedCases} checks passed; no database or application data used.");
    }
}
