using SRScope.Sender;

using CancellationTokenSource cancellation = new();
Console.CancelKeyPress += (_, eventArgs) => { eventArgs.Cancel = true; cancellation.Cancel(); };
return await SenderApp.RunAsync(args, Console.Out, Console.Error, cancellation.Token);
