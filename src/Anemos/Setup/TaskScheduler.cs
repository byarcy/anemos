using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Anemos.Setup
{
    /// <summary>Windows Task Scheduler through its own COM interface. Without "dynamic": its first call takes about 0.15 s, and Anemos asks twice while it opens.</summary>
    internal static class TaskScheduler
    {
        private const int CreateOrUpdate = 6, ValidateOnly = 1, InteractiveToken = 3, ServiceAccount = 5;

        // Only the members that Anemos uses. The numbers are those of the type library in taskschd.dll.
        [ComImport, Guid("2faba4c7-4da9-4013-9697-20cc3fd40f85"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
        private interface ITaskService
        {
            [DispId(1)] ITaskFolder GetFolder(string path);
            [DispId(4)] void Connect(object server, object user, object domain, object password);
        }

        [ComImport, Guid("8cfac062-a080-4c15-9a88-aa7c2af80dfc"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
        private interface ITaskFolder
        {
            [DispId(7)] IRegisteredTask GetTask(string path);
            [DispId(9)] void DeleteTask(string name, int flags);
            [DispId(10)] IRegisteredTask RegisterTask(string path, string xml, int flags, object user, object password, int logonType, object security);
        }

        [ComImport, Guid("9c86f320-dee3-4dd1-b972-a303f26b061e"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
        private interface IRegisteredTask
        {
            [DispId(3)] bool Enabled { get; set; }
            [DispId(5)] object Run(object parameters);
            [DispId(17)] void Stop(int flags);
        }

        private static ITaskFolder Folder()
        {
            var service = (ITaskService)Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            service.Connect(null, null, null, null);
            return service.GetFolder("\\");
        }

        private static IRegisteredTask Find(string name)
        {
            try { return Folder().GetTask(name); }
            catch (FileNotFoundException) { return null; }
            catch (COMException) { return null; }
        }

        public static bool Exists(string name) => Find(name) != null;

        /// <summary>Does nothing when there is no such task.</summary>
        public static void SetEnabled(string name, bool on)
        {
            IRegisteredTask task = Find(name);
            if (task != null && task.Enabled != on) task.Enabled = on;
        }

        public static void Stop(string name) => Find(name)?.Stop(0);

        public static void Run(string name) => (Find(name) ?? throw new FileNotFoundException($"Windows has no task \"{name}\".")).Run(null);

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
