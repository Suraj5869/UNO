using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Uno.Api.Rooms;
using Uno.GameEngine;

public sealed class TwoHostHandoverTests
{
    [Fact]
    [Trait("Category", "TwoHostHandover")]
    public async Task ConnectedPlayersResumeMatchAcrossTwoApiHosts()
    {
        var cs = Environment.GetEnvironmentVariable("UNO_HANDOVER_POSTGRES");
        if (string.IsNullOrWhiteSpace(cs))
        {
            Assert.NotEqual("true", Environment.GetEnvironmentVariable("CI"));
            return;
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = timeout.Token;
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var control = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        WebApplication Build() => UnoApi.Build(new[] {
            "--environment=Development", "--urls=http://127.0.0.1:0",
            "--ConnectionStrings:DefaultConnection=" + cs,
            "--Security:CheckpointKey=" + key,
            "--Deployment:ControlKey=" + control
        }, services => {
            services.AddSingleton(new RuntimeAdmission(false));
            services.AddSingleton(sp => new RuntimeRecoveryService(
                sp.GetRequiredService<RoomStore>(), sp,
                sp.GetRequiredService<ILogger<RuntimeRecoveryService>>(), requireWriterLease: true));
        });
        await using var first = Build();
        await using var second = Build();
        await first.StartAsync(ct);
        try
        {
            var url = first.Urls.Single();
            using var http = new HttpClient { BaseAddress = new Uri(url) };
            var created = await http.PostAsJsonAsync("/api/rooms", new { creatorDisplayName = "Host", maximumPlayers = 2, ruleSet = 0 }, ct);
            created.EnsureSuccessStatusCode();
            var host = (await created.Content.ReadFromJsonAsync<RoomAccessResponse>(cancellationToken: ct))!;
            var code = host.Room.Code;
            var joined = await http.PostAsJsonAsync($"/api/rooms/{code}/join", new { displayName = "Guest" }, ct);
            joined.EnsureSuccessStatusCode();
            var guest = (await joined.Content.ReadFromJsonAsync<RoomAccessResponse>(cancellationToken: ct))!;
            HubConnection Connect(string origin) => new HubConnectionBuilder().WithUrl(origin + "/hubs/uno-room").Build();
            await using var h1 = Connect(url);
            await using var g1 = Connect(url);
            var closedH = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var closedG = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            h1.Closed += _ => { closedH.TrySetResult(); return Task.CompletedTask; };
            g1.Closed += _ => { closedG.TrySetResult(); return Task.CompletedTask; };
            await h1.StartAsync(ct); await g1.StartAsync(ct);
            await h1.InvokeAsync<RoomResponse>("JoinRoom", code, host.AccessToken, ct);
            await g1.InvokeAsync<RoomResponse>("JoinRoom", code, guest.AccessToken, ct);
            (await http.PostAsJsonAsync($"/api/rooms/{code}/start", new { accessToken = host.AccessToken }, ct)).EnsureSuccessStatusCode();
            var before = await h1.InvokeAsync<GameStateResponse>("GetGameState", code, host.AccessToken, ct);
            var guestBefore = await g1.InvokeAsync<GameStateResponse>("GetGameState", code, guest.AccessToken, ct);
            var id = Guid.NewGuid();
            http.DefaultRequestHeaders.Add("X-Deployment-Key", control);
            (await http.PostAsync($"/api/health/deployment/{id}", null, ct)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsJsonAsync("/api/rooms", new { creatorDisplayName = "Blocked", maximumPlayers = 2 }, ct)).StatusCode);
            (await http.DeleteAsync($"/api/health/deployment/{id}", ct)).EnsureSuccessStatusCode();
            Assert.False(first.Services.GetRequiredService<RoomStore>().GetDeploymentStatus().Draining);
            (await http.PostAsync($"/api/health/deployment/{id}", null, ct)).EnsureSuccessStatusCode();
            await second.StartAsync(ct);
            await Task.WhenAll(closedH.Task, closedG.Task).WaitAsync(ct);
            Assert.False(first.Services.GetRequiredService<RuntimeAdmission>().Active);
            Assert.True(second.Services.GetRequiredService<RuntimeAdmission>().Active);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await http.GetAsync("/api/health/ready", ct)).StatusCode);
            var nextUrl = second.Urls.Single();
            using var nextHttp = new HttpClient { BaseAddress = new Uri(nextUrl) };
            Assert.Equal(HttpStatusCode.OK, (await nextHttp.GetAsync("/api/health/ready", ct)).StatusCode);
            await using var h2 = Connect(nextUrl);
            await using var g2 = Connect(nextUrl);
            await h2.StartAsync(ct); await g2.StartAsync(ct);
            await h2.InvokeAsync<RoomResponse>("JoinRoom", code, host.AccessToken, ct);
            await g2.InvokeAsync<RoomResponse>("JoinRoom", code, guest.AccessToken, ct);
            var after = await h2.InvokeAsync<GameStateResponse>("GetGameState", code, host.AccessToken, ct);
            var guestAfter = await g2.InvokeAsync<GameStateResponse>("GetGameState", code, guest.AccessToken, ct);
            Assert.Equal(before.MatchId, after.MatchId);
            Assert.Equal(before.CurrentPlayerId, after.CurrentPlayerId);
            Assert.Equal(before.TopDiscard, after.TopDiscard);
            Assert.Equal(before.DrawPileCount, after.DrawPileCount);
            Assert.True(after.TurnDeadlineUtc >= before.TurnDeadlineUtc);
            Assert.Equal(before.Players.Single(p => p.PlayerId == host.PlayerId).Hand!.ToArray(), after.Players.Single(p => p.PlayerId == host.PlayerId).Hand!.ToArray());
            Assert.Equal(guestBefore.Players.Single(p => p.PlayerId == guest.PlayerId).Hand!.ToArray(), guestAfter.Players.Single(p => p.PlayerId == guest.PlayerId).Hand!.ToArray());
            var current = after.CurrentPlayerId == host.PlayerId ? h2 : g2;
            var token = after.CurrentPlayerId == host.PlayerId ? host.AccessToken : guest.AccessToken;
            var snapshot = await current.InvokeAsync<GameStateResponse>("GetGameState", code, token, ct);
            await current.InvokeAsync("DrawCard", code, token, snapshot.ActionRevision, ct);
            var updated = await current.InvokeAsync<GameStateResponse>("GetGameState", code, token, ct);
            Assert.Equal(snapshot.DrawPileCount - 1, updated.DrawPileCount);
        }
        finally
        {
            await first.StopAsync(CancellationToken.None);
            await second.StopAsync(CancellationToken.None);
        }
    }
}
