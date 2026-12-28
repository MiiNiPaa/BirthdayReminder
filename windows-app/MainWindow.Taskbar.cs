using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Security;

namespace BirthdayReminder
{
    internal sealed partial class MainWindow
    {
        private Exception taskbarIssue;
        private DateTime nextTaskbarAttemptUtc;

        private bool TaskbarAvailable { get { return taskbar != null && taskbar.Supported; } }
        private bool TaskbarActive { get { return TaskbarAvailable && settings.TaskbarBand; } }

        private void RefreshTaskbar(DateTime current)
        {
            if (!TaskbarAvailable)
                return;
            if (!TaskbarActive)
            {
                taskbar.Clear();
                if (taskbarIssue != null)
                {
                    taskbarIssue = null;
                    RefreshDiagnostics();
                }
                return;
            }

            if (taskbar.TakeOpenRequest())
                OpenSummary(current.Date, EventsForNotification(current.Date));
            DateTime utcNow = DateTime.UtcNow;
            if (utcNow < nextTaskbarAttemptUtc)
                return;

            BirthdayEvent first = today.Count > 0 ? today[0] : null;
            string text = first == null ? "" : first.Character.Name;
            if (today.Count > 1)
                text = T("Taskbar.WithRemaining", text, today.Count - 1);
            if (!PublishTaskbar(current.Date, text, first == null ? null : first.Universe))
                nextTaskbarAttemptUtc = utcNow.AddMinutes(1);
        }

        private bool PublishTaskbar(DateTime date, string text, Universe universe)
        {
            try
            {
                int background = universe == null ? 0 : universe.Color;
                Color foreground = universe == null ? Color.White : UniverseColors.TextOn(UniverseColors.Background(universe));
                taskbar.Publish(date, text, background, foreground.ToArgb() & 0xffffff);
                if (taskbarIssue != null)
                {
                    taskbarIssue = null;
                    RefreshDiagnostics();
                }
                return true;
            }
            catch (Exception error)
            {
                if (!(StorageError(error) || error is ExternalException || error is SecurityException))
                    throw;
                taskbarIssue = error;
                RefreshDiagnostics();
                return false;
            }
        }
    }
}
