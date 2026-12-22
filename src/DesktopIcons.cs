using System;
using System.Drawing;
using System.Runtime.InteropServices;
using Accessibility;

namespace WebDesktop
{
    internal static class DesktopIcons
    {
        // Run on a worker thread. MSAA returns physical screen coordinates.
        // A null result means Explorer has changed or is unavailable; callers
        // must keep the overlay empty until a full snapshot is available.
        public static bool TryRead(out Rectangle[] screenBounds)
        {
            screenBounds = null;
            IntPtr list = DesktopHost.FindDesktopIconList();
            if (list == IntPtr.Zero) return false;
            if (!IsWindowVisible(list))
            {
                screenBounds = new Rectangle[0];
                return IsWindow(list);
            }

            IAccessible items = null;
            try
            {
                Guid iid = typeof(IAccessible).GUID;
                if (AccessibleObjectFromWindow(list, unchecked((uint)-4), ref iid, out items) != 0 || items == null)
                    return false;
                // The accessible tree can include the (hidden) list header as
                // an extra child. Only the real items have index-based IDs.
                int count = ItemCount(list);
                if (count < 0 || items.accChildCount < count) return false;
                var rectangles = new Rectangle[count];
                // Native list-view child IDs are one-based item indices.
                for (int index = 0; index < count; index++)
                {
                    int x, y, width, height;
                    items.accLocation(out x, out y, out width, out height, index + 1);
                    if (width <= 0 || height <= 0) return false;
                    rectangles[index] = new Rectangle(x, y, width, height);
                }
                if (ItemCount(list) != count || DesktopHost.FindDesktopIconList() != list) return false;
                screenBounds = rectangles;
                return true;
            }
            catch (COMException) { return false; }
            catch (ArgumentException) { return false; } // List changed during accLocation.
            finally
            {
                if (items != null && Marshal.IsComObject(items)) Marshal.ReleaseComObject(items);
            }
        }

        private static int ItemCount(IntPtr list)
        {
            // LVM_GETITEMCOUNT contains no pointers, even across processes.
            IntPtr count;
            return SendMessageTimeout(list, 0x1004, IntPtr.Zero, IntPtr.Zero, 2, 200, out count) == IntPtr.Zero
                ? -1 : count.ToInt32();
        }

        [DllImport("oleacc.dll")]
        private static extern int AccessibleObjectFromWindow(IntPtr window, uint objectId, ref Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out IAccessible accessible);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam,
            uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr window);
    }
}
