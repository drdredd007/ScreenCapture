using System.Windows;

namespace Moments;

public partial class DeleteRecordingsDialog : Window
{
    internal DeleteRecordingsDialog(FileInfo[] files,int hidden){
        InitializeComponent();
        Question.Text=files.Length==1?"Permanently delete this recording?":$"Permanently delete {files.Length} recordings?";
        Details.Text=$"{files.Sum(file=>(double)file.Length)/1048576:0.#} MB"+(hidden>0?$"   ·   {hidden} hidden by current filters":"");
        FileList.ItemsSource=files.Select(file=>Path.GetRelativePath(Home.Videos,file.FullName)).ToArray();
        Loaded+=(_,_)=>CancelDelete.Focus();
    }
    void Confirm(object sender,RoutedEventArgs e)=>DialogResult=true;
}
