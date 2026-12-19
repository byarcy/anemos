using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;

namespace Anemos.Display
{
    /// <summary>
    /// The safety net: a Windows scheduled task that deletes the override and restarts the driver. It runs as SYSTEM and only uses programs
    /// of Windows, so it works without this program and without anybody logged on. It deletes itself at the end.
    /// </summary>
    public sealed class UndoTask : IUndoTask
    {
        private const int CreateOrUpdate = 6, ServiceAccount = 5;
        private readonly string name;

        public UndoTask(string name) => this.name = name;

        private static dynamic Folder()
        {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            service.Connect();
            return service.GetFolder("\\");
        }

        public bool Armed
        {
            get
            {
                try { return Folder().GetTask(name) != null; }
                catch (FileNotFoundException) { return false; }
                catch (COMException) { return false; }
            }
        }

        public void ArmNow(Panel panel, TimeSpan wait) => Register(panel,
            $"<TimeTrigger><StartBoundary>{DateTime.Now + wait:yyyy-MM-ddTHH:mm:ss}</StartBoundary></TimeTrigger><BootTrigger />");

        public void ArmNextStart(Panel panel, TimeSpan wait) => Register(panel, $"<BootTrigger><Delay>PT{(int)wait.TotalSeconds}S</Delay></BootTrigger>");

        public void Disarm()
        {
            if (Armed) Folder().DeleteTask(name, 0);
            if (Armed) throw new InvalidOperationException("The undo task could not be removed.");
        }

        private void Register(Panel panel, string triggers) =>
            Folder().RegisterTask(name, Xml(name, panel.InstanceId, panel.GpuId, triggers), CreateOrUpdate, null, null, ServiceAccount, null);

        internal static string Xml(string name, string instanceId, string gpuId, string triggers)
        {
            string system = Environment.SystemDirectory;
            string Run(string program, string arguments) =>
                $"<Exec><Command>{SecurityElement.Escape(Path.Combine(system, program))}</Command><Arguments>{SecurityElement.Escape(arguments)}</Arguments></Exec>";
            return $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo><Author>byarcy</Author><Description>Removes the added refresh rates if nobody confirms them</Description></RegistrationInfo>
  <Triggers>{triggers}</Triggers>
  <Principals><Principal id=""Author""><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <StartWhenAvailable>true</StartWhenAvailable>
    <ExecutionTimeLimit>PT5M</ExecutionTimeLimit>
    <Priority>4</Priority>
  </Settings>
  <Actions Context=""Author"">
    {Run("reg.exe", $"delete \"HKLM\\{WindowsScreen.OverridePath(instanceId)}\" /f")}
    {Run("pnputil.exe", $"/restart-device \"{gpuId}\"")}
    {Run("schtasks.exe", $"/delete /tn \"{name}\" /f")}
  </Actions>
</Task>";
        }
    }
}
