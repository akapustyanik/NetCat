using System.Reflection;
using NetCat.Updater;

if (args is not ["--apply-update", var pipe]) return 2;

var version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
try
{
    await UpdateChannel.ReceiveAndApplyAsync(pipe, version);
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
