using SRScope.Receiver;

using CancellationTokenSource cancellation = new();
Console.CancelKeyPress += (_, eventArgs) => { eventArgs.Cancel = true; cancellation.Cancel(); };
return await ReceiverApp.RunAsync(args, Console.Out, Console.Error, cancellation.Token);
