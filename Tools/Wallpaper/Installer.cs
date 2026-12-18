using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SilkWallpaperSetup
{
    internal static class Installer
    {
        internal const string Product="丝与影 · 交互式动态壁纸";
        internal const string Folder="SilkAndShadeWallpaper";
        internal const string ProductId="LcL.SilkAndShadeWallpaper";
        internal const string Mark=".silk-wallpaper-install";
        internal const string Manifest="installed-files.txt";
        internal const string RegistryPath=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\"+ProductId;
        internal const string RunPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
        internal const string EventPrefix=@"Local\LcL.SilkAndShadeWallpaper.";
        internal static string DefaultRoot {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","LcL",Folder);}}
        internal static string StartMenu {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"LcL","丝与影.lnk");}}
        internal static string DesktopLink {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"丝与影.lnk");}}
        static string Quote(string s){return "\""+s.Replace("\"","")+"\"";}
        static string Arg(string[] a,string key){int i=Array.IndexOf(a,key);return i>=0&&i+1<a.Length?a[i+1]:null;}

        [STAThread] static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
#if UNINSTALLER
                string remove=Arg(args,"--remove");
                if(remove!=null)
                {
                    string pid=Arg(args,"--wait-pid");int id;
                    if(int.TryParse(pid,out id))try{Process.GetProcessById(id).WaitForExit(8000);}catch{}
                    bool qa=args.Contains("--test");
                    Remove(remove,!qa,args.Contains("--purge-config"));
                    if(!args.Contains("--silent"))MessageBox.Show("壁纸已卸载。",Product,MessageBoxButtons.OK,MessageBoxIcon.Information);
                    return;
                }
                string path=AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
                bool test=args.Contains("--test");
                if(!IsOwned(path))throw new InvalidOperationException("未找到有效的丝与影安装目录。");
                bool purge=false;
                if(!test)
                {
                    if(MessageBox.Show("确定退出壁纸并卸载？\n个人壁纸配置默认保留。",Product,MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
                    purge=MessageBox.Show("是否同时删除个人壁纸配置和日志？",Product,MessageBoxButtons.YesNo,MessageBoxIcon.Question)==DialogResult.Yes;
                }
                // Run the uninstaller outside the installation directory so
                // that Windows can remove the installed executable itself.
                string temp=Path.Combine(Path.GetTempPath(),"SilkWallpaper-Uninstall-"+Guid.NewGuid().ToString("N")+".exe");
                File.Copy(Application.ExecutablePath,temp);
                Process.Start(new ProcessStartInfo(temp,"--remove "+Quote(path)+" --wait-pid "+Process.GetCurrentProcess().Id+
                    (test?" --test --silent":"")+(purge?" --purge-config":"")){UseShellExecute=false,WorkingDirectory=Path.GetTempPath()});
#else
                string testPath=Arg(args,"--test-install");
                if(testPath!=null)
                {
                    Install(testPath,false,false,false,null);
                    return;
                }
                // Maintenance update of this product only. Preserve the
                // existing install path, shortcuts, startup choice and config.
                if(args.Contains("--update-installed"))
                {
                    string existing=ExistingInstall();
                    if(!IsOwned(existing))throw new IOException("未找到丝与影现有安装。");
                    Install(existing,true,File.Exists(DesktopLink),StartupEnabled(existing),null);
                    if(args.Contains("--launch"))
                        Process.Start(new ProcessStartInfo(Path.Combine(existing,"SilkWallpaper.exe")){WorkingDirectory=existing,UseShellExecute=true});
                    return;
                }
                Application.Run(new SetupForm());
#endif
            }
            catch(Exception ex)
            {
                if(args.Contains("--test")||args.Contains("--test-install")||args.Contains("--update-installed")||args.Contains("--silent"))
                {try{File.AppendAllText(Path.Combine(Path.GetTempPath(),"SilkWallpaper-SetupError.log"),DateTime.Now+" "+ex+Environment.NewLine);}catch{} Environment.ExitCode=1;return;}
                MessageBox.Show(ex.Message,Product,MessageBoxButtons.OK,MessageBoxIcon.Error);
                Environment.ExitCode=1;
            }
        }

        internal static bool IsOwned(string dir)
        {
            try{return File.Exists(Path.Combine(dir,Mark)) && File.ReadAllText(Path.Combine(dir,Mark)).Trim()==ProductId;}
            catch{return false;}
        }

        internal static string ExistingInstall()
        {
            using(var k=Registry.CurrentUser.OpenSubKey(RegistryPath))
            {
                string p=k==null?null:k.GetValue("InstallLocation") as string;
                return p!=null&&IsOwned(p)?p:DefaultRoot;
            }
        }

        internal static bool StartupEnabled(string dir)
        {
            using(var key=Registry.CurrentUser.OpenSubKey(RunPath))
                return key!=null&&string.Equals(key.GetValue(ProductId) as string,Quote(Path.Combine(dir,"SilkWallpaper.exe")),StringComparison.OrdinalIgnoreCase);
        }

        static void StopHost()
        {
            try{using(var signal=EventWaitHandle.OpenExisting(EventPrefix+"stop"))signal.Set();}
            catch(WaitHandleCannotBeOpenedException){return;}
            try
            {
                using(var m=Mutex.OpenExisting(EventPrefix+"host"))
                {
                    bool owned=false;
                    try{owned=m.WaitOne(12000);}catch(AbandonedMutexException){owned=true;}
                    if(!owned)throw new IOException("壁纸仍在运行。请从托盘退出后重试。");
                    m.ReleaseMutex();
                }
            }
            catch(WaitHandleCannotBeOpenedException){}
        }

        static string SafeRoot(string path)
        {
            string dir=Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            string root=Path.GetPathRoot(dir).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            if(string.Equals(dir,root,StringComparison.OrdinalIgnoreCase))throw new IOException("请选择专用安装目录。");
            if(Directory.Exists(dir)&&(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("安装目录不能是目录联接或符号链接。");
            return dir;
        }

        static string SafeFile(string dir,string name)
        {
            if(string.IsNullOrWhiteSpace(name)||Path.IsPathRooted(name))throw new IOException("安装包文件路径无效。");
            string prefix=dir.TrimEnd('\\','/')+Path.DirectorySeparatorChar;
            string path=Path.GetFullPath(Path.Combine(dir,name.Replace('/',Path.DirectorySeparatorChar)));
            if(!path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new IOException("安装包文件路径超出目录。");
            return path;
        }

        internal static void Install(string target,bool register,bool desktopShortcut,bool startup,Action<int,string> progress)
        {
            string dir=SafeRoot(target);
            if(Directory.Exists(dir)&&Directory.EnumerateFileSystemEntries(dir).Any()&&!IsOwned(dir))
                throw new IOException("安装目录已包含其他文件。请选择空目录或原丝与影安装目录。");
            if(register)StopHost();
            string parent=Path.GetDirectoryName(dir);
            Directory.CreateDirectory(parent);
            string stage=Path.Combine(parent,".silk-stage-"+Guid.NewGuid().ToString("N"));
            string backup=null;
            Directory.CreateDirectory(stage);
            try
            {
                using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("SilkWallpaper.payload"))
                {
                    if(stream==null)throw new IOException("安装包数据缺失。");
                    using(var zip=new ZipArchive(stream,ZipArchiveMode.Read,false))
                    {
                        var entries=zip.Entries.Where(e=>!string.IsNullOrEmpty(e.Name)).ToArray();
                        var names=new List<string>();
                        int i=0;
                        foreach(var entry in entries)
                        {
                            string dest=SafeFile(stage,entry.FullName);
                            Directory.CreateDirectory(Path.GetDirectoryName(dest));
                            using(var source=entry.Open())
                            using(var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None))source.CopyTo(output);
                            names.Add(entry.FullName);
                            i++;
                            if(progress!=null)progress(i*88/Math.Max(1,entries.Length),"正在解包 "+i+"/"+entries.Length);
                        }
                        if(!File.Exists(Path.Combine(stage,"SilkWallpaper.exe"))||
                           !File.Exists(Path.Combine(stage,"Player","SilkWallpaperPlayer.exe"))||
                           !File.Exists(Path.Combine(stage,"Uninstall.exe")))
                            throw new IOException("安装包缺少必要文件。");
                        File.WriteAllLines(Path.Combine(stage,Manifest),names);
                        File.WriteAllText(Path.Combine(stage,Mark),ProductId);
                    }
                }
                if(Directory.Exists(dir))
                {
                    if(IsOwned(dir))
                    {
                        backup=dir+".previous-"+Guid.NewGuid().ToString("N");
                        Directory.Move(dir,backup);
                    }
                    else Directory.Delete(dir,false);
                }
                try{Directory.Move(stage,dir);}
                catch{if(backup!=null&&!Directory.Exists(dir))Directory.Move(backup,dir);throw;}
                if(register)
                {
                    if(progress!=null)progress(94,"正在创建快捷方式及卸载入口");
                    Register(dir,desktopShortcut,startup);
                }
                if(backup!=null)
                {
                    // Only remove files the older install declared; preserve
                    // any user-added files and unknown folders in the backup.
                    try{DeleteInstalledFiles(backup);}catch{}
                }
                if(progress!=null)progress(100,"安装完成");
            }
            finally
            {
                if(Directory.Exists(stage))try{Directory.Delete(stage,true);}catch{}
            }
        }

        static void Shortcut(string link,string exe)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(link));
            Type type=Type.GetTypeFromProgID("WScript.Shell",true);
            object shell=Activator.CreateInstance(type);
            object shortcut=null;
            try{
                shortcut=type.InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[]{link});
                Type t=shortcut.GetType();
                t.InvokeMember("TargetPath",BindingFlags.SetProperty,null,shortcut,new object[]{exe});
                t.InvokeMember("WorkingDirectory",BindingFlags.SetProperty,null,shortcut,new object[]{Path.GetDirectoryName(exe)});
                t.InvokeMember("Description",BindingFlags.SetProperty,null,shortcut,new object[]{Product});
                t.InvokeMember("IconLocation",BindingFlags.SetProperty,null,shortcut,new object[]{exe+",0"});
                t.InvokeMember("Save",BindingFlags.InvokeMethod,null,shortcut,null);
            }finally{
                if(shortcut!=null)System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shortcut);
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
            }
        }

        static void Register(string dir,bool desktop,bool startup)
        {
            string exe=Path.Combine(dir,"SilkWallpaper.exe");
            Shortcut(StartMenu,exe);
            if(desktop)Shortcut(DesktopLink,exe);
            else if(File.Exists(DesktopLink))File.Delete(DesktopLink);
            using(var key=Registry.CurrentUser.CreateSubKey(RegistryPath))
            {
                key.SetValue("DisplayName",Product);
                key.SetValue("DisplayVersion","0.2.4");
                key.SetValue("Publisher","LcL");
                key.SetValue("InstallLocation",dir);
                key.SetValue("DisplayIcon",exe);
                key.SetValue("UninstallString",Quote(Path.Combine(dir,"Uninstall.exe")));
                key.SetValue("NoModify",1,RegistryValueKind.DWord);
                key.SetValue("NoRepair",1,RegistryValueKind.DWord);
                long size=Directory.GetFiles(dir,"*",SearchOption.AllDirectories).Sum(f=>new FileInfo(f).Length);
                key.SetValue("EstimatedSize",(int)Math.Min(int.MaxValue,size/1024),RegistryValueKind.DWord);
            }
            using(var key=Registry.CurrentUser.CreateSubKey(RunPath))
            {
                if(startup)key.SetValue(ProductId,Quote(exe));
                else key.DeleteValue(ProductId,false);
            }
        }

        static void DeleteInstalledFiles(string path)
        {
            string dir=SafeRoot(path);
            if(!IsOwned(dir))throw new IOException("拒绝移除非丝与影安装目录。");
            string manifest=Path.Combine(dir,Manifest);
            if(!File.Exists(manifest))throw new IOException("安装文件清单缺失，拒绝递归删除目录。");
            var files=File.ReadAllLines(manifest).Select(n=>SafeFile(dir,n)).ToArray();
            var folders=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string f in files)
            {
                string p=Path.GetDirectoryName(f);
                while(!string.Equals(p,dir,StringComparison.OrdinalIgnoreCase))
                {folders.Add(p);p=Path.GetDirectoryName(p);}
                if(File.Exists(f))
                {
                    // Never traverse a junction while deleting installed files.
                    string q=Path.GetDirectoryName(f);bool safe=true;
                    while(!string.Equals(q,dir,StringComparison.OrdinalIgnoreCase))
                    {
                        if(Directory.Exists(q)&&(File.GetAttributes(q)&FileAttributes.ReparsePoint)!=0){safe=false;break;}
                        q=Path.GetDirectoryName(q);
                    }
                    if(safe)File.Delete(f);
                }
            }
            File.Delete(manifest);File.Delete(Path.Combine(dir,Mark));
            foreach(string p in folders.OrderByDescending(x=>x.Length))
                try{if(Directory.Exists(p)&&(File.GetAttributes(p)&FileAttributes.ReparsePoint)==0)Directory.Delete(p,false);}catch(IOException){}
            try{Directory.Delete(dir,false);}catch(IOException){}
        }

        internal static void Remove(string target,bool register,bool purge)
        {
            string dir=SafeRoot(target);
            if(!IsOwned(dir))throw new IOException("卸载目录验证失败。");
            if(register)StopHost();
            DeleteInstalledFiles(dir);
            if(register)
            {
                using(var key=Registry.CurrentUser.OpenSubKey(RegistryPath))
                {
                    if(key!=null&&string.Equals(key.GetValue("InstallLocation") as string,dir,StringComparison.OrdinalIgnoreCase))
                    {
                        using(var run=Registry.CurrentUser.OpenSubKey(RunPath,true))
                            if(run!=null&&string.Equals(run.GetValue(ProductId) as string,Quote(Path.Combine(dir,"SilkWallpaper.exe")),StringComparison.OrdinalIgnoreCase))
                                run.DeleteValue(ProductId,false);
                        foreach(string link in new[]{StartMenu,DesktopLink})try{File.Delete(link);}catch{}
                        Registry.CurrentUser.DeleteSubKeyTree(RegistryPath,false);
                    }
                }
                if(purge)
                {
                    string config=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LcL",Folder);
                    foreach(string name in new[]{"host.ini","viewer.json","host.log","player.log","status.txt"})
                        try{File.Delete(Path.Combine(config,name));}catch{}
                    try{Directory.Delete(config,false);}catch{}
                }
            }
        }

#if !UNINSTALLER
        internal sealed class SetupForm : Form
        {
            TextBox location;
            CheckBox startup,desktop,start;
            Button browse,install,cancel;
            ProgressBar progress;
            Label status;
            bool working,done;
            internal SetupForm()
            {
                Text=Product+" 安装程序";
                Font=new Font("Microsoft YaHei UI",10);
                AutoScaleDimensions=new SizeF(96F,96F);AutoScaleMode=AutoScaleMode.Dpi;
                ClientSize=new Size(555,394);
                StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedDialog;
                MaximizeBox=false;MinimizeBox=false;BackColor=Color.FromArgb(246,247,251);
                Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                var head=new Panel{Dock=DockStyle.Top,Height=105,BackColor=Color.FromArgb(43,32,65)};
                head.Controls.Add(new Label{Text="丝与影",Font=new Font("Microsoft YaHei UI",22,FontStyle.Bold),ForeColor=Color.White,AutoSize=true,Location=new Point(23,15)});
                head.Controls.Add(new Label{Text="实时交互式动态壁纸  ·  Windows x64  ·  v0.2.4",Font=new Font("Microsoft YaHei UI",10),ForeColor=Color.FromArgb(220,213,240),AutoSize=true,Location=new Point(27,62)});
                Controls.Add(head);
                Controls.Add(new Label{Text="安装位置",AutoSize=true,Location=new Point(25,123)});
                location=new TextBox{Text=ExistingInstall(),ReadOnly=true,TabStop=false,Multiline=true,WordWrap=true,ScrollBars=ScrollBars.Vertical,Location=new Point(27,150),Size=new Size(414,48)};
                browse=new Button{Text="浏览…",Location=new Point(449,158),Size=new Size(78,30)};
                browse.Click+=(s,e)=>{using(var dialog=new FolderBrowserDialog{Description="选择安装目录的上级文件夹",ShowNewFolderButton=true})if(dialog.ShowDialog(this)==DialogResult.OK){
                    string p=dialog.SelectedPath.TrimEnd('\\');
                    location.Text=string.Equals(Path.GetFileName(p),Folder,StringComparison.OrdinalIgnoreCase)?p:Path.Combine(p,Folder);
                }};
                Controls.Add(location);Controls.Add(browse);
                desktop=new CheckBox{Text="创建桌面快捷方式",Checked=!IsOwned(ExistingInstall())||File.Exists(DesktopLink),AutoSize=true,Location=new Point(27,212)};
                startup=new CheckBox{Text="登录 Windows 时自动启动",Checked=StartupEnabled(ExistingInstall()),AutoSize=true,Location=new Point(255,212)};
                start=new CheckBox{Text="安装完成后启动壁纸",Checked=true,AutoSize=true,Location=new Point(27,240)};
                Controls.Add(desktop);Controls.Add(startup);Controls.Add(start);
                progress=new ProgressBar{Location=new Point(27,298),Size=new Size(500,12),Style=ProgressBarStyle.Continuous};
                status=new Label{Text="无需管理员权限。可在 Windows 设置中卸载。",AutoSize=true,Location=new Point(27,270),ForeColor=Color.FromArgb(94,91,110)};
                Controls.Add(progress);Controls.Add(status);
                install=new Button{Text="安装",Location=new Point(393,337),Size=new Size(134,36),FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(95,72,151),ForeColor=Color.White};
                install.FlatAppearance.BorderSize=0;
                cancel=new Button{Text="取消",Location=new Point(289,337),Size=new Size(94,36)};
                cancel.Click+=(s,e)=>Close();install.Click+=(s,e)=>Execute();
                Controls.Add(install);Controls.Add(cancel);
                FormClosing+=(s,e)=>{if(working)e.Cancel=true;};
            }
            void Execute()
            {
                if(done){Close();return;}
                working=true;install.Enabled=browse.Enabled=cancel.Enabled=desktop.Enabled=startup.Enabled=start.Enabled=false;
                string path=location.Text;bool autoStart=startup.Checked,link=desktop.Checked,launch=start.Checked;
                var thread=new Thread(()=>{
                    try
                    {
                        Install(path,true,link,autoStart,(p,msg)=>BeginInvoke((Action)(()=>{progress.Value=p;status.Text=msg;})));
                        BeginInvoke((Action)(()=>{
                            done=true;working=false;install.Enabled=true;install.Text="完成";cancel.Visible=false;
                            status.Text="安装完成。启动后可双击托盘图标进入交互模式。";
                            if(launch)try{Process.Start(new ProcessStartInfo(Path.Combine(path,"SilkWallpaper.exe")){WorkingDirectory=path,UseShellExecute=true});}catch(Exception ex){status.Text="安装完成，启动失败："+ex.Message;}
                        }));
                    }
                    catch(Exception ex){BeginInvoke((Action)(()=>{
                        working=false;install.Enabled=browse.Enabled=cancel.Enabled=desktop.Enabled=startup.Enabled=start.Enabled=true;
                        status.Text="安装失败";MessageBox.Show(this,ex.Message,Product,MessageBoxButtons.OK,MessageBoxIcon.Error);
                    }));}
                });thread.IsBackground=true;thread.SetApartmentState(ApartmentState.STA);thread.Start();
            }
        }
#endif
    }
}
