using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

// Framework's managed AutomationElement omits ShowContextMenu. Generate
// from the installed type library and use csc /link to embed the interfaces.
internal sealed class BuildAutomation : ITypeLibImporterNotifySink {
    [DllImport("oleaut32.dll",CharSet=CharSet.Unicode,PreserveSig=false)]
    static extern void LoadTypeLibEx(string file,int registration,out ITypeLib library);
    public void ReportEvent(ImporterEventKind kind,int code,string message){}
    public Assembly ResolveRef(object library){return null;}
    public static void Main(){
        ITypeLib library;
        LoadTypeLibEx(Environment.SystemDirectory+@"\UIAutomationCore.dll",2,out library);
        const string name="TrayAutomation.dll";
        var output=new TypeLibConverter().ConvertTypeLibToAssembly(library,name,
            TypeLibImporterFlags.None,new BuildAutomation(),null,null,"TrayAutomation",null);
        output.Save(name);
    }
}
