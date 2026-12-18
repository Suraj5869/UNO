using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Uno.Api.Rooms;

public sealed class CheckpointSecurityTests
{
    [Fact]
    public void AnchorReconcilesOnlyAnExactOneGenerationLag()
    {
        const string checkpoint = """{"Version":2,"Nonce":"n","Ciphertext":"c","Tag":"t","Generation":8}""";
        var digest=CheckpointAnchor.Digest(checkpoint);

        Assert.Equal(CheckpointAnchor.RecoveryAction.AlreadyCurrent,
            CheckpointAnchor.GetRecoveryAction(new CheckpointAnchor.AnchorRow(8,digest),8,checkpoint));
        Assert.Equal(CheckpointAnchor.RecoveryAction.AdvanceOneGeneration,
            CheckpointAnchor.GetRecoveryAction(new CheckpointAnchor.AnchorRow(7,"previous-digest"),8,checkpoint));

        Assert.Throws<InvalidOperationException>(() =>
            CheckpointAnchor.GetRecoveryAction(new CheckpointAnchor.AnchorRow(8,"wrong-digest"),8,checkpoint));
        Assert.Throws<InvalidOperationException>(() =>
            CheckpointAnchor.GetRecoveryAction(new CheckpointAnchor.AnchorRow(9,digest),8,checkpoint));
        Assert.Throws<InvalidOperationException>(() =>
            CheckpointAnchor.GetRecoveryAction(new CheckpointAnchor.AnchorRow(6,"older-digest"),8,checkpoint));
        Assert.Throws<InvalidOperationException>(() =>
            CheckpointAnchor.GetRecoveryAction(null,8,checkpoint));
    }

    [Fact]
    public void AuthenticatedLegacyUpgradeAndGenerationBinding()
    {
        var key=RandomNumberGenerator.GetBytes(32);
        using var services=new ServiceCollection().AddSingleton<IConfiguration>(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            { ["Security:CheckpointKey"]=Convert.ToBase64String(key) }).Build()).BuildServiceProvider();
        using var service=new RuntimeRecoveryService(new RoomStore(),services,NullLogger<RuntimeRecoveryService>.Instance);
        var encrypt=typeof(RuntimeRecoveryService).GetMethod("Encrypt",BindingFlags.Instance|BindingFlags.NonPublic)!;
        var decrypt=typeof(RuntimeRecoveryService).GetMethod("Decrypt",BindingFlags.Instance|BindingFlags.NonPublic)!;
        const string payload="{\"Pending\":[]}";
        string Decode(string json,long generation)=>(string)decrypt.Invoke(service,new object[]{json,generation})!;
        var current=(string)encrypt.Invoke(service,new object[]{payload,1L})!;
        Assert.Equal(payload,Decode(current,1));
        Assert.Throws<TargetInvocationException>(()=>Decode(current,2));
        var nonce=RandomNumberGenerator.GetBytes(12);
        var plain=Encoding.UTF8.GetBytes(payload);
        var cipher=new byte[plain.Length];
        var tag=new byte[16];
        using(var aes=new AesGcm(key,16))
            aes.Encrypt(nonce,plain,cipher,tag,Encoding.UTF8.GetBytes("uno-runtime-v1"));
        var legacy=JsonSerializer.Serialize(new {Version=1,Nonce=Convert.ToBase64String(nonce),Ciphertext=Convert.ToBase64String(cipher),Tag=Convert.ToBase64String(tag)});
        Assert.Equal(payload,Decode(legacy,0));
        Assert.Throws<TargetInvocationException>(()=>Decode(legacy,1));
        var tampered=System.Text.Json.Nodes.JsonNode.Parse(current)!;
        tampered["Tag"]=Convert.ToBase64String(new byte[16]);
        Assert.IsAssignableFrom<CryptographicException>(Assert.Throws<TargetInvocationException>(()=>Decode(tampered.ToJsonString(),1)).InnerException);
    }
}
