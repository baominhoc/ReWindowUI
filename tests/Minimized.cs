using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;

namespace ReWindow
{
    internal sealed partial class Dock
    {
        // Only this test's own off-screen fixture ever receives WM_CLOSE.
        static void CheckWindowClose(Dock dock)
        {
            var target=new Window {Left=-14000,Top=-14000,Width=300,Height=100,ShowInTaskbar=false,
                ShowActivated=false,Title="ReWindow test document"};
            int requests=0;
            bool closed=false;
            target.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e) {e.Cancel=++requests==1;};
            target.Closed+=delegate {closed=true;};
            try {
                target.Show();
                var task=new TaskItem {Handle=new WindowInteropHelper(target).Handle,Minimized=true,Title=target.Title};
                using(var p=Process.GetCurrentProcess()) task.Pid=p.Id;
                Require(!Windows.RequestCloseMinimized(task),"Stale entry closed a restored window");
                target.WindowState=WindowState.Minimized;
                WaitForAnimation(()=>target.WindowState==WindowState.Minimized);
                task.Pid++;
                Require(!Windows.RequestCloseMinimized(task),"Window with a different owner was targeted");
                task.Pid--;
                task.Minimized=false;
                Require(!Windows.RequestCloseMinimized(task),"Non-minimized entry was targeted");
                task.Minimized=true;
                dock.ApplyTasks(new List<TaskItem>{task},IntPtr.Zero);
                dock.TestPanel("minimized");
                var close=Named<Button>(dock.flyout.Body,"Close window · "+task.Title);
                dock.Dispatcher.BeginInvoke(new Action(()=>Click(close)));
                WaitForAnimation(()=>requests==1);
                Require(!closed && target.IsVisible && !close.IsEnabled && dock.activeResults.Items.Contains(task),
                    "Close cancellation ignored or double submission allowed");
                WaitForAnimation(()=>close.IsEnabled);
                dock.Dispatcher.BeginInvoke(new Action(()=>Click(close)));
                WaitForAnimation(()=>closed);
                dock.ApplyTasks(new List<TaskItem>(),IntPtr.Zero);
                Require(dock.page=="minimized" && dock.activeResults.Items.Count==0,"Closed item or stale popup retained");
                Require(!Windows.RequestCloseMinimized(task) && requests==2,"Stale window handle accepted");
                dock.Dismiss();
                Console.WriteLine("Native close, cancellation, restore and stale handle guards passed");
            } finally {
                if(!closed) {requests=2;target.Close();}
            }
        }

        static void MinimizedChecks()
        {
            var original=Profile.Serialize();
            bool motion=UI.Motion;
            Profile.Parse(new[]{"top"});UI.Motion=false;
            var dock=new Dock(delegate {},new FakePlayback {Ready=true,Level=50},delegate {});
            try {
                dock.area=new Rect(-15000,-15000,1440,860);
                dock.PopulateFixture(4,12);
                dock.BuildBar();
                var badge=dock.minimizedButton;
                Require(!badge.Focusable && dock.minimizedCount.Text=="4" &&
                    dock.minimizedBadge.Visibility==Visibility.Visible,"Minimized button incorrect");
                var rows=dock.tasks.Select(t=>new TaskItem {Title=t.Title,Handle=t.Handle,Pid=t.Pid,
                    Minimized=t.Minimized,Icon=t.Icon}).ToList();
                dock.TestPanel("minimized");
                var list=dock.activeResults;
                Require(list.Items.Count==4 && list.Items.Cast<TaskItem>().All(t=>t.Minimized),"Non-minimized window in list");
                var panel=dock.flyout.Body;
                Save(panel,"minimized");
                var close=Named<Button>(panel,"Close window · Window 0 - Demo");
                Require(close.IsEnabled && Named<Button>(panel,"Restore Window 0 - Demo").IsEnabled,
                    "Required row actions missing");
                dock.query.Text="Window 0";
                Require(list.Items.Count==1,"Search included unrelated windows");
                rows[0].Minimized=false;
                rows[2].Minimized=true;
                dock.ApplyTasks(rows,IntPtr.Zero);
                Require(dock.activeResults==list && dock.query.Text=="Window 0" && list.Items.Count==0,
                    "Live minimize/restore lost filter or returned stale entry");
                dock.query.Text="";
                rows[2].Title="Renamed";
                rows[3].Minimized=false;
                dock.ApplyTasks(rows,IntPtr.Zero);
                dock.flyout.UpdateLayout();
                Require(list.Items.Count==3 && badge==dock.minimizedButton && dock.minimizedCount.Text=="3",
                    "Badge failed to update without rebuilding the bar");
                Require(Named<Button>(panel,"Close window · Renamed").IsEnabled,"Stale title on close button");
                var previous=list.Items[0];
                rows[2].Pid++;
                dock.ApplyTasks(rows,IntPtr.Zero);
                Require(!list.Items.Contains(previous),"A reused handle retained the prior window");
                foreach(var task in rows) task.Minimized=false;
                dock.ApplyTasks(rows,IntPtr.Zero);
                Require(list.Items.Count==0 && dock.minimizedBadge.Visibility==Visibility.Collapsed &&
                    Visuals<TextBlock>(panel).Any(t=>t.Text=="No minimized windows."),"Missing empty state");
                dock.Dismiss();
                dock.TestPanel("tasks");
                Require(dock.activeResults.Items.Count==rows.Count &&
                    !Visuals<Button>(dock.flyout.Body).Any(b=>AutomationProperties.GetName(b).StartsWith("Close window · ")),
                    "Open windows switcher changed");
                dock.Dismiss();
                dock.area=new Rect(-15000,-15000,320,490);
                dock.PopulateFixture(2,120);
                foreach(var task in dock.tasks) task.Minimized=true;
                dock.BuildBar();Layout(dock.islands);
                Require(dock.taskButtons.Count==0 && dock.minimizedCount.Text=="99+" &&
                    AutomationProperties.GetName(dock.minimizedButton).EndsWith("120"),"Narrow overflow badge failed");
                ClickBarButton(dock.minimizedButton);
                Require(dock.page=="minimized","First click did not open minimized windows");
                ClickBarButton(dock.minimizedButton,dock.Dismiss);
                Require(dock.page==null && dock.flyout==null,"Click after lost focus reopened popup");
                Console.WriteLine("Minimized filter, live search, count, overflow, empty view and toggle passed");
                CheckWindowClose(dock);
            } finally {dock.Close();Profile.Parse(original);UI.Motion=motion;}
        }
    }
}
