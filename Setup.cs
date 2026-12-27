using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using System.Diagnostics;
using Microsoft.Win32;

[assembly: AssemblyVersion("2.4.0.0")]
class Setup
{
    static string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Paker");
    static string App=Path.Combine(Home,"Paker.exe");
    static string Shortcut=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Paker.lnk");
    static void Link(string path,string app,string args){
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link=shell.CreateShortcut(path);
        link.TargetPath=app;
        link.Arguments=args;
        link.IconLocation=app+",0";
        link.WorkingDirectory=Path.GetDirectoryName(app);
        link.Description=args==""?"Paker — nowe archiwum":"Paker — menedżer archiwów";
        link.Save();
        dynamic check=shell.CreateShortcut(path);
        if(!String.Equals(check.TargetPath,app,StringComparison.OrdinalIgnoreCase)||check.Arguments!=args)throw new IOException("Nie udało się potwierdzić skrótu "+path);
    }
    static void DesktopLinks(string dir,string app){
        if(String.IsNullOrEmpty(dir))throw new IOException("Nie znaleziono pulpitu użytkownika.");
        Link(Path.Combine(dir,"Paker.lnk"),app,"");
        Link(Path.Combine(dir,"Paker - Menedżer archiwów.lnk"),app,"--manager");
    }
    static void Copy(string name,string destination){
        using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using(var output=File.Open(destination,FileMode.CreateNew,FileAccess.Write))
            input.CopyTo(output);
    }
    [STAThread] static int Main(string[] args){
        try{
            if(args.Length==1&&args[0]=="--verify"){
                var tmp=Path.Combine(Path.GetTempPath(),"paker-installer-"+Guid.NewGuid());
                Directory.CreateDirectory(tmp);
                Copy("app",Path.Combine(tmp,"Paker.exe"));
                Copy("help",Path.Combine(tmp,"Instrukcja.txt"));
                DesktopLinks(tmp,Path.Combine(tmp,"Paker.exe"));
                File.WriteAllText(Path.Combine(tmp,"verified.txt"),"OK");
                return 0;
            }
            if(MessageBox.Show("Zainstalować Paker 2.4 w folderze użytkownika?\n\n"+Home+
                "\n\nProgram wymaga .NET Desktop Runtime 10 x64 oraz 7-Zip. Do formatu RAR i kreatora EXE potrzebny jest WinRAR. Instalator doda skrót w menu Start i dwa na pulpicie (Paker oraz Menedżer archiwów). Poprzednia wersja w tym folderze zostanie zachowana jako kopia.",
                "Paker 2.4",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return 0;
            Directory.CreateDirectory(Home);
            string suffix="."+Guid.NewGuid().ToString("N");
            foreach(string name in new[]{"Paker.exe","Instrukcja.txt"}){
                string file=Path.Combine(Home,name);
                Copy(name=="Paker.exe"?"app":"help",file+suffix);
                if(File.Exists(file))File.Replace(file+suffix,file,file+suffix+".bak");
                else File.Move(file+suffix,file);
            }
            Link(Shortcut,App,"");
            DesktopLinks(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),App);
            Associations.Register(App);
            using(var key=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Paker")){
                key.SetValue("DisplayName","Paker");
                key.SetValue("DisplayVersion","2.4.0");
                key.SetValue("Publisher","zetmar-collab");
                key.SetValue("DisplayIcon",App);
                key.SetValue("InstallLocation",Home);
                key.SetValue("UninstallString","\""+App+"\" --uninstall");
                key.SetValue("NoModify",1);
                key.SetValue("NoRepair",1);
            }
            if(MessageBox.Show("Zainstalowano Paker. Uruchomić program?","Paker",MessageBoxButtons.YesNo)==DialogResult.Yes)Process.Start(App);
            return 0;
        }catch(Exception ex){
            if(args.Length==0)MessageBox.Show(ex.Message,"Instalator Pakera");
            return 1;
        }
    }
}

