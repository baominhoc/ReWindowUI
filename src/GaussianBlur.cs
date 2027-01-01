using System;
using System.Runtime.InteropServices;
using Windows.Graphics.Effects;
using Windows.UI.Composition;

namespace ReWindow
{
    // Direct2D effect metadata consumed by the Windows compositor. The pixels
    // are processed by Windows, with no capture or readback in ReWindow.
    [ComVisible(true), Guid("2FC57384-A068-44D7-A331-30982FCF7177")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IGraphicsEffectD2D1Interop
    {
        void GetEffectId(out Guid id);
        void GetNamedPropertyMapping([MarshalAs(UnmanagedType.LPWStr)] string name,out uint index,out uint mapping);
        void GetPropertyCount(out uint count);
        void GetProperty(uint index,out IntPtr value);
        void GetSource(uint index,out IntPtr source);
        void GetSourceCount(out uint count);
    }

    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    public sealed class GaussianBlur : IGraphicsEffect, IGraphicsEffectSource, IGraphicsEffectD2D1Interop
    {
        internal const string Input="Backdrop", Amount="Frost.Sigma";
        readonly IGraphicsEffectSource source=new CompositionEffectSourceParameter(Input);
        public string Name {get;set;}

        internal GaussianBlur()
        {
            Name="Frost";
            var id=typeof(IPropertyValueStatics).GUID;
            const string type="Windows.Foundation.PropertyValue";
            IntPtr h;
            Marshal.ThrowExceptionForHR(WindowsCreateString(type,type.Length,out h));
            try { Marshal.ThrowExceptionForHR(RoGetActivationFactory(h,ref id,out factory)); }
            finally { WindowsDeleteString(h); }
        }

        public void GetEffectId(out Guid id) {id=new Guid("1FEB6D69-2FE6-4AC9-8C58-1D7F93E7A6A5");}
        public void GetPropertyCount(out uint count) {count=3;}
        public void GetSourceCount(out uint count) {count=1;}
        public void GetNamedPropertyMapping(string name,out uint index,out uint mapping)
        {
            if(name!="Sigma") throw new ArgumentException("Unknown Gaussian property", "name");
            index=0;mapping=1; // Direct mapping to D2D1_GAUSSIANBLUR_PROP_STANDARD_DEVIATION.
        }
        public void GetProperty(uint index,out IntPtr value)
        {
            IntPtr boxed;
            switch(index) {
                case 0: factory.CreateSingle(Profile.BlurSigma,out boxed);break;
                case 1: factory.CreateUInt32(1,out boxed);break; // Balanced optimization.
                case 2: factory.CreateUInt32(1,out boxed);break; // Clamp edges instead of fading to black.
                default: throw new ArgumentOutOfRangeException("index");
            }
            var iid=new Guid("4BD682DD-7554-40E9-9A9B-82654EDE7E62");
            try { Marshal.ThrowExceptionForHR(Marshal.QueryInterface(boxed,ref iid,out value)); }
            finally { Marshal.Release(boxed); }
        }
        public void GetSource(uint index,out IntPtr result)
        {
            if(index!=0) throw new ArgumentOutOfRangeException("index");
            result=Marshal.GetComInterfaceForObject(source,typeof(IGraphicsEffectSource));
        }

        // .NET Framework unboxes PropertyValue.CreateSingle automatically.
        // Use its native factory so GetProperty can return an IPropertyValue.
        readonly IPropertyValueStatics factory;
        [ComImport, Guid("629BDBC8-D932-4FF4-96B9-8D96C5C1E858")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyValueStatics
        {
            void GetIids(out uint n,out IntPtr ids);
            void GetRuntimeClassName(out IntPtr name);
            void GetTrustLevel(out int level);
            void CreateEmpty(out IntPtr result);
            void CreateUInt8(byte v,out IntPtr result);
            void CreateInt16(short v,out IntPtr result);
            void CreateUInt16(ushort v,out IntPtr result);
            void CreateInt32(int v,out IntPtr result);
            void CreateUInt32(uint v,out IntPtr result);
            void CreateInt64(long v,out IntPtr result);
            void CreateUInt64(ulong v,out IntPtr result);
            void CreateSingle(float v,out IntPtr result);
        }
        [DllImport("combase.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int WindowsCreateString(string source,int length,out IntPtr value);
        [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr value);
        [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr name,ref Guid id,
            [MarshalAs(UnmanagedType.Interface)] out IPropertyValueStatics result);
    }
}
