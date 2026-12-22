using Microsoft.AspNetCore.SignalR.Client;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace DonateMonitor.ServiceListener
{
    internal class ECPay : IServiceListener
    {
        // 綠界權杖效期 15 分鐘，比照官方頁面只沿用 10 分鐘，超過就重新取得
        private static readonly TimeSpan TokenReuseTime = TimeSpan.FromMinutes(10);
        private static readonly HttpClient _http = CreateHttpClient();
        private static long _tokenFetchedAtTicks = 0;

        private HubConnection _connection;

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            client.DefaultRequestHeaders.Add("User-Agent", "DonateMonitor/v1.0");
            return client;
        }

        public static void MarkTokenFetched()
        {
            Interlocked.Exchange(ref _tokenFetchedAtTicks, DateTime.UtcNow.Ticks);
        }

        // 權杖被伺服器拒絕 (401/403) 時，讓下一次連線重新取得權杖
        private static void ExpireTokenIfRejected(Exception error)
        {
            string text = error?.ToString();
            if (text != null && (text.Contains("401") || text.Contains("403")))
                Interlocked.Exchange(ref _tokenFetchedAtTicks, 0);
        }

        private static async Task<string> GetTokenAsync()
        {
            var age = DateTime.UtcNow - new DateTime(Interlocked.Read(ref _tokenFetchedAtTicks), DateTimeKind.Utc);
            if (age < TokenReuseTime)
                return Global.ECPAY_LoginToken;

            // 失敗時直接拋出例外，讓這次連線失敗並由重試機制稍後再試
            using (var response = await _http.PostAsync(Global.ECPAY_TokenURL, new StringContent("")).ConfigureAwait(false))
            {
                // 不用 EnsureSuccessStatusCode，避免與 SignalR 的 401/403 混淆
                if (!response.IsSuccessStatusCode)
                    throw new InvalidOperationException($"取得綠界權杖失敗: {response.StatusCode}");

                string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                string newToken = JObject.Parse(json)["token"]?.ToString();
                if (string.IsNullOrEmpty(newToken))
                    throw new InvalidOperationException("綠界沒有回傳權杖");

                Global.ECPAY_LoginToken = newToken;
                MarkTokenFetched();
                return newToken;
            }
        }

        // 不放棄重連：第 n 次等 min(60 秒, 2^n 秒)，再加 0~5 秒隨機
        private class ReconnectPolicy : IRetryPolicy
        {
            private readonly Random _random = new Random();

            public TimeSpan? NextRetryDelay(RetryContext retryContext)
            {
                ExpireTokenIfRejected(retryContext.RetryReason);
                double seconds = Math.Min(60, Math.Pow(2, retryContext.PreviousRetryCount));
                return TimeSpan.FromSeconds(seconds + _random.NextDouble() * 5);
            }
        }

        public async Task StartAsync(Monitor monitor, CancellationToken token)
        {
            try
            {
                _connection = new HubConnectionBuilder()
            .WithUrl(
#if DEBUG
                "https://signalr-stage.ecpay.com.tw/donateHub",
#else
                "https://signalr.ecpay.com.tw/donateHub",
#endif
                options =>
                {
                    options.AccessTokenProvider = GetTokenAsync;
                }
            )
            .WithAutomaticReconnect(new ReconnectPolicy())
            .Build();

                _connection.On<string, string, string>(
                    Global.ECPAY_ListenKey,
                    (name, amount, msg) =>
                    {
                        try
                        {
#if DEBUG
                            Console.WriteLine(
                                $"name={name}, amount={amount}, msg={msg}"
                            );
#endif
                            monitor.AppendLogFromECPay(name, amount, msg);
                        }
                        catch (Exception ex)
                        {
                            Global.WriteErrorLog($"[ECPay] event handle error: {ex}");
                        }
                    }
                );

                _connection.Closed += async (error) =>
                {
                    monitor.SetActiveECPay(false);
                    monitor.AddLog("與綠界伺服器連線中斷");
#if DEBUG
                    Console.WriteLine($"ECPay closed");
#endif
                };

                _connection.Reconnecting += (error) =>
                {
                    monitor.SetActiveECPay(false);
                    monitor.AddLog("嘗試重新與綠界伺服器連線中...");
#if DEBUG
                    Console.WriteLine($"ECPay Reconnecting");
#endif
                    return Task.CompletedTask;
                };

                _connection.Reconnected += (connectionId) =>
                {
                    monitor.SetActiveECPay(true);
                    monitor.AddLog("與綠界伺服器重新連線成功");
#if DEBUG
                    Console.WriteLine($"ECPay Reconnected");
#endif
                    return Task.CompletedTask;
                };

                // WithAutomaticReconnect 不處理第一次連線失敗，需自行重試
                var startPolicy = new ReconnectPolicy();
                for (long retry = 0; ; retry++)
                {
                    try
                    {
                        await _connection.StartAsync(token);
                        break;
                    }
                    catch (Exception ex) when (!token.IsCancellationRequested)
                    {
                        Global.WriteErrorLog($"[ECPay] connect failed: {ex}");
                        monitor.AddLog($"與綠界伺服器連線失敗，稍後重試: {ex.Message}");
                        var delay = startPolicy.NextRetryDelay(new RetryContext { PreviousRetryCount = retry, RetryReason = ex });
                        await Task.Delay(delay.Value, token);
                    }
                }
#if DEBUG
                Console.WriteLine("ECPay connected");
#endif
                monitor.AddLog("與綠界伺服器連線成功");
                monitor.SetActiveECPay(true);

                // 🔥 關鍵：等到 token 被取消，才離開 StartAsync
                await Task.Delay(Timeout.Infinite, token);
            }
            catch (OperationCanceledException)
            {
                monitor.SetActiveECPay(false);
                await StopAsync();
            }
            catch (Exception ex)
            {
                monitor.AddLog($"啟動綠界服務失敗: {ex.Message}");
            }
        }

        public async Task StopAsync()
        {
            if (_connection != null)
            {
                await _connection.StopAsync();
                if (_connection != null)
                    await _connection.DisposeAsync();
                _connection = null;
            }
        }
    }
}
