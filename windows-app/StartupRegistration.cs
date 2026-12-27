using System;
using System.IO;
using System.Runtime.InteropServices;

namespace BirthdayReminder
{
    internal interface IStartupRegistration
    {
        bool IsEnabled();
        void SetEnabled(bool enabled);
    }

    internal sealed class StartupRegistration : IStartupRegistration
    {
        internal const string Argument = "--startup";
        private const int TaskNotFound = unchecked((int)0x80070002);
        private const int LogonTrigger = 9;
        private const int ExecuteAction = 0;
        private const int CreateOrUpdate = 6;
        private const int InteractiveToken = 3;
        private readonly string executable;
        private readonly string user;
        private readonly string taskName;

        public StartupRegistration(string executable, string user)
        {
            this.executable = executable;
            this.user = user;
            taskName = "Birthday Reminder (" + user + ")";
        }

        public bool IsEnabled()
        {
            return WithScheduler((service, folder) =>
            {
                try
                {
                    dynamic task = folder.GetTask(taskName);
                    if (!(bool)task.Enabled)
                        return false;
                    dynamic definition = task.Definition;
                    dynamic actions = definition.Actions;
                    dynamic triggers = definition.Triggers;
                    return triggers.Count == 1 && triggers[1].Type == LogonTrigger && triggers[1].Enabled
                        && actions.Count == 1 && actions[1].Type == ExecuteAction
                        && string.Equals((string)actions[1].Path, executable, StringComparison.OrdinalIgnoreCase)
                        && (string)actions[1].Arguments == Argument;
                }
                catch (Exception error)
                {
                    if (error.HResult != TaskNotFound)
                        throw;
                    return false;
                }
            });
        }

        public void SetEnabled(bool enabled)
        {
            WithScheduler((service, folder) =>
            {
                if (enabled)
                {
                    dynamic definition = service.NewTask(0);
                    definition.RegistrationInfo.Description = "Starts Birthday Reminder in the notification area at sign-in.";
                    definition.Settings.DisallowStartIfOnBatteries = false;
                    definition.Settings.StopIfGoingOnBatteries = false;
                    definition.Settings.ExecutionTimeLimit = "PT0S";

                    dynamic trigger = definition.Triggers.Create(LogonTrigger);
                    trigger.UserId = user;

                    dynamic action = definition.Actions.Create(ExecuteAction);
                    action.Path = executable;
                    action.Arguments = Argument;
                    action.WorkingDirectory = Path.GetDirectoryName(executable);

                    folder.RegisterTaskDefinition(taskName, definition, CreateOrUpdate, user, null, InteractiveToken, null);
                }
                else
                {
                    try { folder.DeleteTask(taskName, 0); }
                    catch (Exception error)
                    {
                        if (error.HResult != TaskNotFound)
                            throw;
                    }
                }
                return true;
            });
        }

        private static bool WithScheduler(Func<dynamic, dynamic, bool> action)
        {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
            dynamic folder = null;
            try
            {
                service.Connect();
                folder = service.GetFolder(@"\");
                return action((object)service, (object)folder);
            }
            finally
            {
                if (folder != null)
                    Marshal.ReleaseComObject((object)folder);
                Marshal.ReleaseComObject((object)service);
            }
        }
    }
}
