using System.Windows;
using System.Windows.Input;

namespace Moments;

public partial class MainWindow
{
    Task? deleteWork;
    bool libraryBusy=>batchSending || deleteWork!=null;

    void LibraryKeyDown(object sender,KeyEventArgs e){
        if(e.Key!=Key.Delete || Keyboard.Modifiers!=ModifierKeys.None || !ClipList.IsKeyboardFocusWithin)return;
        e.Handled=true;
        if(!e.IsRepeat)DeleteSelectedRecordings(sender,e);
    }

    async void DeleteSelectedRecordings(object sender,RoutedEventArgs e){
        if(page!=1 || libraryBusy || quitting || installingUpdate || updateHandedOff)return;
        var files=libraryEntries.Where(entry=>batchSelection.Contains(entry.File.FullName)).Select(entry=>entry.File).ToArray();
        if(files.Length==0)return;
        int hidden=files.Length-visibleLibrary.Count(entry=>batchSelection.Contains(entry.File.FullName));
        var dialog=new DeleteRecordingsDialog(files,hidden){Owner=this};
        if(dialog.ShowDialog()!=true)return;

        try{
            var job=Task.Run(()=>DeleteLibraryFiles(files));
            deleteWork=job;
            UpdateBatchControls();UpdateButtons(updateCancel!=null);
            var (removed,errors)=await job;
            if(quitting)return;
            await LoadLibraryAsync();Editing.RefreshTimelineLibrary();
            string status=removed==1?"1 recording deleted.":$"{removed} recordings deleted.";
            if(errors.Count>0){
                status+=" "+string.Join(Environment.NewLine,errors);
                Home.Log("Library deletion: "+status);
            }
            Message(status);
        }catch(Exception ex){if(!quitting)Message("Deletion failed. "+ex.Message);Home.Log("Library deletion: "+ex);}
        finally{
            deleteWork=null;
            if(!quitting){UpdateBatchControls();UpdateButtons(updateCancel!=null);}
        }
    }

    static (int Removed,List<string> Errors) DeleteLibraryFiles(FileInfo[] files){
        int removed=0;
        var errors=new List<string>();
        foreach(var file in files){
            string thumb;
            try{
                var current=new FileInfo(file.FullName);
                if(!current.Exists || current.Length!=file.Length || current.LastWriteTimeUtc!=file.LastWriteTimeUtc){
                    errors.Add(file.Name+" changed or is no longer available.");continue;
                }
                thumb=Media.ThumbnailPath(file);
                File.Delete(file.FullName);
                removed++;
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
                errors.Add(file.Name+": "+ex.Message);continue;
            }
            foreach(string extra in new[]{file.FullName+".events.json",thumb}){
                try{File.Delete(extra);}
                catch(DirectoryNotFoundException){} // The thumbnail cache may never have been created.
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){errors.Add(Path.GetFileName(extra)+": "+ex.Message);}
            }
        }
        return (removed,errors);
    }
}
