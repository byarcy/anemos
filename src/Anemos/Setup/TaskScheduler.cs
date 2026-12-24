using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Anemos.Setup
{
    /// <summary>Windows Task Scheduler through its own COM interface.</summary>
    internal static class TaskScheduler
    {
        private const int CreateOrUpdate = 6, ValidateOnly = 1, InteractiveToken = 3, ServiceAccount = 5;

        private static dynamic Folder()
        {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            service.Connect();
            return service.GetFolder("\\");
        }

        private static dynamic Find(string name)
        {
            try { return Folder().GetTask(name); }
            catch (FileNotFoundException) { return null; }
            catch (COMException) { return null; }
        }

        public static bool Exists(string name) => Find(name) != null;

        /// <summary>Does nothing when there is no such task.</summary>
        public static void SetEnabled(string name, bool on)
        {
            dynamic task = Find(name);
            if (task != null && (bool)task.Enabled != on) task.Enabled = on;
        }

        public static void Stop(string name) => Find(name)?.Stop(0);

        public static void Run(string name) => Find(name).Run(null);

        public static void Delete(string name)
        {
            if (Exists(name)) Folder().DeleteTask(name, 0);
        }

        public static void Register(string name, string xml) =>
            Folder().RegisterTask(name, xml, CreateOrUpdate, null, null, InteractiveToken, null);

        /// <summary>For a task that Windows runs by itself, without a user.</summary>
        public static void RegisterForSystem(string name, string xml) =>
            Folder().RegisterTask(name, xml, CreateOrUpdate, null, null, ServiceAccount, null);

        /// <summary>Windows reads the description and registers nothing. It throws when something is wrong.</summary>
        public static void Check(string name, string xml) =>
            Folder().RegisterTask(name, xml, ValidateOnly, null, null, InteractiveToken, null);
    }
}
