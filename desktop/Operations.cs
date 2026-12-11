using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

using Row = System.Collections.Generic.Dictionary<string, object>;

namespace SchoolDiary.Desktop
{
    public partial class MainWindow
    {
        private bool Confirm(string text) => MessageBox.Show(this,text,"Подтверждение",MessageBoxButton.YesNo,
            MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;

        private void AddLesson_Click(object sender,RoutedEventArgs e) => LessonEditor(null);
        private void EditLesson_Click(object sender,RoutedEventArgs e)
        {
            if (ScheduleGrid.SelectedItem is Row row) LessonEditor(row);
            else Status.Text = "Выберите урок в расписании.";
        }

        private async void LessonEditor(Row row)
        {
            if (busy) return;
            int classId = row?.Id("classId") ?? Selected(ClassBox);
            int subjectId = row?.Id("subjectId") ?? Selected(SubjectBox);
            var subject = subjects.FirstOrDefault(x=>x.Id()==subjectId);
            if (classId == 0 || subjectId == 0 || (row == null && subject == null))
            {
                Status.Text = "Выберите класс и назначенный предмет перед добавлением урока.";
                return;
            }
            int teacherId = row?.Id("teacherId") ?? subject.Id("teacherId");
            string context = row == null
                ? (ClassBox.SelectedItem as Choice)?.Name+" · "+subject.Text("name")
                : row.Text("className")+" · "+row.Text("subject")+" · "+row.Text("teacher");
            var editor = new Editor(this,row == null ? "Новый урок" : "Изменение урока",context);
            editor.Drop("day","День недели",Days,row?.Get("dayOfWeek"));
            editor.Drop("number","Номер урока",Enumerable.Range(1,12).Select(n=>new Choice(n,n.ToString())).ToList(),row?.Get("lessonNumber"));
            editor.Text("start","Начало (ЧЧ:ММ)",row?.Text("startTime") ?? "08:30",5);
            editor.Text("end","Окончание (ЧЧ:ММ)",row?.Text("endTime") ?? "09:15",5);
            editor.Text("room","Кабинет",row?.Text("room") ?? "",50);
            if (editor.ShowDialog()!=true) return;
            var x = editor.Values();
            await Run(async ()=>
            {
                var body = new {classId,subjectId,teacherId,dayOfWeek=x.Id("day"),lessonNumber=x.Id("number"),
                    startTime=x.Text("start"),endTime=x.Text("end"),room=x.Text("room")};
                await api.Send("teacher/schedule"+(row == null ? "" : "/"+row.Id()),row == null ? "POST" : "PUT",body);
                await LoadSchedule();
                Status.Text = "Урок сохранён.";
            },"Сохраняем урок…");
        }

        private async void DeleteLesson_Click(object sender,RoutedEventArgs e)
        {
            if (!(ScheduleGrid.SelectedItem is Row row)) { Status.Text="Выберите урок в расписании."; return; }
            if (!Confirm("Удалить урок «"+row.Text("subject")+"» из расписания класса "+row.Text("className")+"?")) return;
            await Run(async ()=>
            {
                await api.Send("teacher/schedule/"+row.Id(),"DELETE");
                await LoadSchedule();
                Status.Text = "Урок удалён.";
            },"Удаляем урок…");
        }

        private async void EditGrade_Click(object sender,RoutedEventArgs e)
        {
            if (busy) return;
            var cell = GradeGrid.CurrentCell;
            var key = cell.Column?.SortMemberPath ?? "";
            if (!(cell.Item is Row pupil) || !key.StartsWith("lesson") || !int.TryParse(key.Substring(6),out var lessonId))
            {
                Status.Text = "Выберите ячейку ученика в колонке урока.";
                return;
            }
            int studentId = pupil.Id();
            var old = gradeValues.FirstOrDefault(g=>g.Id("studentId")==studentId && g.Id("lessonDateId")==lessonId);
            var lesson = gradeLessons.Single(l=>l.Id()==lessonId);
            var options = old == null ? Values : WithFirst("Удалить оценку",Values,0);
            var editor = new Editor(this,"Оценка за урок",pupil.Text("name")+" · "+lesson.Text("date").Substring(0,10));
            editor.Drop("value","Оценка",options,old?.Get("value") ?? 5);
            editor.Text("comment","Комментарий",old?.Text("comment") ?? "");
            if (editor.ShowDialog()!=true) return;
            var data = editor.Values();
            var value = data.Id("value");
            if (value==0 && !Confirm("Удалить оценку ученика "+pupil.Text("name")+"?")) return;
            await Run(async ()=>
            {
                if (value==0) await api.Send("teacher/grades/"+old.Id(),"DELETE");
                else await api.Send(old == null ? "teacher/grades" : "teacher/grades/"+old.Id(),old == null ? "POST" : "PUT",
                    new {studentId,lessonDateId=lessonId,value,comment=data.Text("comment")});
                await LoadGradebook();
                Status.Text = value==0 ? "Оценка удалена." : "Оценка сохранена.";
            },value==0 ? "Удаляем оценку…" : "Сохраняем оценку…");
        }

        private async void Approve_Click(object sender,RoutedEventArgs e)
        {
            if (busy) return;
            if (!(FinalGrid.SelectedItem is Row row)) { Status.Text="Выберите ученика в ведомости."; return; }
            var recommend = row.Get("recommended");
            var choices = recommend == null ? Values : WithFirst("По рекомендации ("+recommend+")",Values,0);
            var editor = new Editor(this,"Утверждение итоговой оценки",row.Text("name")+" · "+(FinalTerm.SelectedItem as Choice)?.Name);
            editor.Drop("value","Итоговая оценка",choices,row.Get("finalValue") ?? (recommend == null ? 5 : 0));
            editor.Text("comment","Комментарий",row.Text("comment"));
            if (editor.ShowDialog()!=true) return;
            var values = editor.Values();
            int value = values.Id("value");
            int? term = Selected(FinalTerm)>0 ? (int?)Selected(FinalTerm) : null;
            await Run(async ()=>
            {
                await api.Send("teacher/final-grades","PUT",new {classId=Selected(ClassBox),subjectId=Selected(SubjectBox),
                    studentId=row.Id("studentId"),termId=term,value=value==0 ? (int?)null : value,comment=values.Text("comment")});
                await LoadFinal();
                Status.Text = "Итоговая оценка утверждена.";
            },"Утверждаем оценку…");
        }

        private void AddEntry_Click(object sender,RoutedEventArgs e) => DirectoryEditor(null);
        private void EditEntry_Click(object sender,RoutedEventArgs e)
        {
            if (DirectoryGrid.SelectedItem is Row row) DirectoryEditor(row);
            else Status.Text = "Выберите запись в справочнике.";
        }

        private async void DirectoryEditor(Row row)
        {
            if (busy || CurrentDirectory == null) return;
            var directory = CurrentDirectory;
            var key = directory.Text("key");
            var editor = new Editor(this,directory.Text("name"),row == null ? "Новая запись" : "Изменение записи");
            foreach (var field in directory.Get("fields").AsRows())
            {
                var name = field.Text("key");
                var label = field.Text("label");
                var kind = field.Text("kind");
                var prop = char.ToLowerInvariant(name[0])+name.Substring(1);
                var value = row.Get(prop);
                switch (kind)
                {
                    case "choice":
                        var choices = Choices(lookups.Get(field.Text("options")).AsRows());
                        if (!(bool)field.Get("required")) choices = WithFirst("—",choices);
                        if (row != null && name=="Role") choices = choices.Where(c=>Equals(c.Id,value)).ToList();
                        editor.Drop(name,label,choices,value);
                        break;
                    case "date": editor.Day(name,label,row.Text(prop)); break;
                    case "bool": editor.Bool(name,label,value is bool yes ? yes : name=="IsActive"); break;
                    case "password": editor.Password(name,row==null ? "Пароль (от 12 символов)" : "Новый пароль (если меняется)"); break;
                    default: editor.Text(name,label,row.Text(prop),field.Id("max")>0 ? field.Id("max") : 12); break;
                }
            }
            if (editor.ShowDialog()!=true) return;
            await Run(async ()=>
            {
                await api.Send("admin/"+key+(row==null ? "" : "/"+row.Id()),row==null ? "POST" : "PUT",editor.Values());
                await LoadClasses();
                await LoadDirectory();
                Status.Text = "Запись сохранена.";
            },"Сохраняем запись…");
        }

        private async void DeleteEntry_Click(object sender,RoutedEventArgs e)
        {
            if (!(DirectoryGrid.SelectedItem is Row row) || CurrentDirectory == null)
            {
                Status.Text = "Выберите запись в справочнике.";
                return;
            }
            var key = CurrentDirectory.Text("key");
            if (!Confirm(key=="users" ? "Отключить выбранную учётную запись?" : "Удалить выбранную запись?")) return;
            await Run(async ()=>
            {
                await api.Send("admin/"+key+"/"+row.Id(),"DELETE");
                await LoadClasses();
                await LoadDirectory();
                Status.Text = key=="users" ? "Учётная запись отключена." : "Запись удалена.";
            },"Обновляем справочник…");
        }

        private void Export_Click(object sender,RoutedEventArgs e)
        {
            var grid = Tabs.SelectedIndex==1 ? GradeGrid : FinalGrid;
            var records = grid.Items.OfType<Row>().ToList();
            if (records.Count==0) { Status.Text="В ведомости нет строк для экспорта."; return; }
            var dialog = new SaveFileDialog { Filter="CSV (*.csv)|*.csv", FileName="Ведомость.csv" };
            if (dialog.ShowDialog(this)!=true) return;
            try
            {
                var columns = grid.Columns.OrderBy(c=>c.DisplayIndex).ToList();
                var lines = new[] { string.Join(";",columns.Select(c=>Csv(c.Header))) }.Concat(
                    records.Select(r=>string.Join(";",columns.Select(c=>Csv(r.Get(c.SortMemberPath))))));
                File.WriteAllLines(dialog.FileName,lines,new UTF8Encoding(true));
                Status.Text="Ведомость экспортирована.";
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            { Status.Text="Не удалось сохранить файл. Выберите доступную папку."; }
        }

        private static string Csv(object value)
        {
            var text = Convert.ToString(value,CultureInfo.CurrentCulture) ?? "";
            if (text.Length>0 && "=+-@\t\r\n".Contains(text[0])) text="'"+text;
            return "\""+text.Replace("\"","\"\"")+"\"";
        }
    }
}
