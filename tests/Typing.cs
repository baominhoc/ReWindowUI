using System;
using System.Linq;
using System.Windows;

namespace ReWindow
{
    internal sealed partial class Dock
    {
        const string VietnameseOn="Bấm để dừng Gõ Tiếng Việt (Ctrl+Shift)";
        const string VietnameseOff="Bấm để bật Gõ Tiếng Việt (Ctrl+Shift)";

        static void TypingChecks(bool live)
        {
            Require(VietnameseTray.Mode(VietnameseOn)=="V" && VietnameseTray.Mode(VietnameseOff)=="E",
                "Reversed GoTiengViet action");
            Require(VietnameseTray.Mode(null)==null && VietnameseTray.Mode("Other app - Gõ Tiếng Việt")==null,
                "Unrecognized notification icon accepted");
            var dock=new Dock(delegate {},new FakePlayback(),delegate {});
            dock.area=new Rect(-15000,-15000,1920,1080);
            dock.PopulateFixture(4,9);
            dock.BuildBar();
            bool vietnamese=true;
            if(!live) dock.readTyping=delegate(bool press) {
                if(press) vietnamese=!vietnamese;
                return vietnamese?VietnameseOn:VietnameseOff;
            };
            try {
                dock.PollTyping();
                WaitForAnimation(()=>!dock.checkingTyping);
                Require(dock.typingButton!=null,"GoTiengViet not detected");
                var initial=dock.typingLabel.Text;
                var button=dock.typingButton;
                var size=Layout(dock.islands);
                Require(!button.Focusable && button.ActualWidth>=30,"V/E control layout or focus");
                var origin=Windows.Cursor(1);
                var foreground=Windows.GetForegroundWindow();
                double movement=0;
                Func<bool> settled=delegate {
                    if(live) movement=Math.Max(movement,(Windows.Cursor(1)-origin).Length);
                    return !dock.checkingTyping;
                };
                try {
                    ClickBarButton(button);
                    WaitForAnimation(settled);
                    Require(dock.typingLabel.Text!=initial,"V/E button did not change mode");
                    Require(button==dock.typingButton && Layout(dock.islands)==size,"Mode change moved the dock");
                    Console.WriteLine("GoTiengViet: "+initial+" -> "+dock.typingLabel.Text);
                } finally {
                    if(dock.typingLabel!=null && dock.typingLabel.Text!=initial) {
                        ClickBarButton(button);
                        WaitForAnimation(settled);
                    }
                }
                Require(dock.typingLabel.Text==initial,"Input mode not restored");
                if(live) {
                    Console.WriteLine("Live input restored: "+initial);
                    Console.WriteLine("Peak pointer displacement: {0:F1}px",movement);
                    Require(movement==0,"Pointer moved during the V/E check");
                    Require(Windows.GetForegroundWindow()==foreground,"Switching changed the foreground window");
                    return;
                }
                vietnamese=false;
                dock.PollTyping();
                WaitForAnimation(()=>!dock.checkingTyping);
                Require(dock.typingLabel.Text=="E","Keyboard change not synchronized");
                ClickBarButton(button);
                ClickBarButton(button);
                WaitForAnimation(()=>!dock.checkingTyping);
                Require(dock.typingLabel.Text=="E","Double click did not round-trip");
                dock.UpdateTyping(null);
                Require(dock.typingButton!=null,"Missing one poll should not remove the control");
                dock.UpdateTyping(null);
                Require(dock.typingButton==null && Layout(dock.islands).Width<size.Width,"Stale V/E button");
                dock.UpdateTyping(VietnameseOn);
                Require(dock.typingButton!=null && dock.typingLabel.Text=="V","GoTiengViet did not reappear");
                Console.WriteLine("V/E status, external change, repeated click and tray restart passed");
            } finally {dock.Close();}
        }
    }
}
