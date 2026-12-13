using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

using Row = System.Collections.Generic.Dictionary<string, object>;

namespace SchoolDiary.Desktop
{
    public partial class MainWindow : Window
    {
        private readonly DiaryClient api = new DiaryClient();
        private bool busy;
        private bool admin;
        private bool signedIn;
        private Row lookups;
        private List<Row> directories = new List<Row>();
        private List<Row> subjects = new List<Row>();
        private List<Row> gradePupils = new List<Row>();
        private List<Row> gradeLessons = new List<Row>();
        private List<Row> gradeValues = new List<Row>();
        private static readonly string[] Weekdays = { "Понедельник","Вторник","Среда","Четверг","Пятница","Суббота","Воскресенье" };
        private static List<Choice> Days => Weekdays.Select((name,i)=>new Choice(i+1,name)).ToList();
        private static List<Choice> Values => Enumerable.Range(2,4).Select(n=>new Choice(n,n.ToString())).ToList();
        private static int Selected(ComboBox box) => Convert.ToInt32(box.SelectedValue);
        private static string DateString(DateTime date) => date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);

        public MainWindow()
        {
            InitializeComponent();
            Language = System.Windows.Markup.XmlLanguage.GetLanguage("ru-RU");
            var addressFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "server-url.txt");
            if (File.Exists(addressFile))
            {
                try { ServerAddress.Text = File.ReadAllText(addressFile).Trim(); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
            }
            WeekdayBox.ItemsSource = WithFirst("Все дни", Days);
            WeekdayBox.SelectedIndex = 0;
            FromDate.SelectedDate = DateTime.Today.AddDays(-13);
            ToDate.SelectedDate = DateTime.Today;
            foreach (var grid in new[] { ScheduleGrid, GradeGrid, FinalGrid, DirectoryGrid })
                grid.Sorting += SortGrid;
            Status.Text = "Войдите под учётной записью учителя или администратора.";
        }

        private async Task Run(Func<Task> action, string feedback = "Загружаем данные…")
        {
            if (busy) return;
            busy = true;
            Screen.IsEnabled = false;
            LogoutButton.IsEnabled = false;
            Status.Text = feedback;
            try { await action(); }
            catch (DiaryError error)
            {
                if (error.Code == HttpStatusCode.Unauthorized && signedIn) ResetSignIn();
                Status.Text = error.Message;
            }
            catch (HttpRequestException) { Status.Text = "Сервер недоступен. Проверьте адрес и соединение."; }
            catch (TaskCanceledException) { Status.Text = "Сервер не ответил вовремя. Повторите операцию."; }
            catch (InvalidOperationException error) { Status.Text = error.Message; }
            finally
            {
                busy = false;
                Screen.IsEnabled = true;
                LogoutButton.IsEnabled = true;
            }
        }

        private async void Login_Click(object sender, RoutedEventArgs e) => await Run(async () =>
        {
            api.Connect(ServerAddress.Text);
            Row actor = null;
            try
            {
                actor = (Row)await api.Send("auth/login","POST",new {login=LoginName.Text,password=LoginPassword.Password});
                api.Token = actor.Text("token");
                var role = actor.Text("role");
                if (role != "Admin" && role != "Teacher")
                    throw new InvalidOperationException("В рабочее место могут войти учитель и администратор.");
                admin = role == "Admin";
                AdminTab.Visibility = admin ? Visibility.Visible : Visibility.Collapsed;
                TeacherBox.Visibility = admin ? Visibility.Visible : Visibility.Collapsed;
                if (admin)
                {
                    directories = await api.Rows("admin/schema");
                    DirectoryBox.ItemsSource = Choices(directories,"key");
                    DirectoryBox.SelectedIndex = 0;
                }
                Tabs.SelectedIndex = 0;
                await LoadClasses();
                await LoadTabs();
                LoginPanel.Visibility = Visibility.Collapsed;
                Desk.Visibility = Visibility.Visible;
                LogoutButton.Visibility = Visibility.Visible;
                ActorLabel.Text = actor.Text("name") + " · " + (admin ? "Администратор" : "Учитель");
                LoginPassword.Clear();
                signedIn = true;
            }
            catch
            {
                if (actor != null)
                {
                    try { await api.Send("auth/logout","POST"); }
                    catch (Exception error) when (error is HttpRequestException || error is TaskCanceledException || error is DiaryError || error is InvalidOperationException) { }
                }
                ResetSignIn();
                throw;
            }
        },"Проверяем учётную запись…");

        private async void Logout_Click(object sender, RoutedEventArgs e) => await Run(async () =>
        {
            await api.Send("auth/logout","POST");
            ResetSignIn();
            Status.Text = "Сеанс завершён.";
        },"Завершаем сеанс…");

        private void ResetSignIn()
        {
            signedIn = false;
            api.Token = null;
            Desk.Visibility = Visibility.Collapsed;
            LogoutButton.Visibility = Visibility.Collapsed;
            LoginPanel.Visibility = Visibility.Visible;
            ActorLabel.Text = "";
            LoginPassword.Clear();
            ScheduleGrid.ItemsSource = GradeGrid.ItemsSource = FinalGrid.ItemsSource = DirectoryGrid.ItemsSource = null;
            gradePupils.Clear();
            gradeLessons.Clear();
            gradeValues.Clear();
            lookups = null;
        }

        private async Task LoadClasses()
        {
            var oldClass = Selected(ClassBox);
            if (admin)
            {
                lookups = await api.Item("admin/lookups");
                Select(TeacherBox,WithFirst("Все учителя",Choices(lookups.Get("teachers").AsRows())),TeacherBox.SelectedValue);
            }
            var classes = admin ? lookups.Get("classes").AsRows() : await api.Rows("teacher/classes");
            Select(ClassBox,Choices(classes),oldClass);
            await LoadSubjects();
        }

        private async Task LoadSubjects()
        {
            var classId = Selected(ClassBox);
            var oldSubject = Selected(SubjectBox);
            subjects = classId > 0 ? await api.Rows("teacher/subjects?classId="+classId) : new List<Row>();
            Select(SubjectBox,Choices(subjects),oldSubject);
            var periods = subjects.Count > 0 ? await api.Rows("teacher/terms?classId="+classId) : new List<Row>();
            Select(GradeTerm,WithFirst("Все четверти",Choices(periods)),GradeTerm.SelectedValue);
            bool firstLoad = FinalTerm.ItemsSource == null;
            Select(FinalTerm,WithFirst("Учебный год",Choices(periods)),FinalTerm.SelectedValue);
            if (firstLoad && periods.Count > 0)
            {
                var current = periods.Find(r => r.Text("startDate").Substring(0,10).CompareTo(DateString(DateTime.Today)) <= 0
                    && r.Text("endDate").Substring(0,10).CompareTo(DateString(DateTime.Today)) >= 0);
                if (current != null) FinalTerm.SelectedValue = current.Id();
            }
        }

        private static void Select(ComboBox box, List<Choice> values, object selected)
        {
            box.ItemsSource = values;
            box.SelectedValue = selected;
            if (box.SelectedIndex < 0 && values.Count > 0) box.SelectedIndex = 0;
        }

        private async void Class_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!signedIn || busy) return;
            await Run(async () => { await LoadSubjects(); await LoadTabs(); });
        }
        private async void Scope_Changed(object sender, RoutedEventArgs e)
        {
            if (!signedIn || busy) return;
            await Run(LoadTabs);
        }
        private async void Tabs_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (ReferenceEquals(e.Source,Tabs) && signedIn && !busy) await Run(LoadTabs);
        }
        private async void Refresh_Click(object sender, RoutedEventArgs e) => await Run(LoadTabs);

        private async Task LoadTabs()
        {
            Scope.Visibility = Tabs.SelectedIndex == 3 ? Visibility.Collapsed : Visibility.Visible;
            if (Tabs.SelectedIndex == 0) await LoadSchedule();
            else if (Tabs.SelectedIndex == 3) await LoadDirectory();
            else if (Selected(ClassBox) == 0 || Selected(SubjectBox) == 0)
            {
                GradeGrid.ItemsSource = FinalGrid.ItemsSource = null;
                Status.Text = "Выберите класс и назначенный предмет.";
            }
            else if (Tabs.SelectedIndex == 1) await LoadGradebook();
            else if (Tabs.SelectedIndex == 2) await LoadFinal();
        }

        private async Task LoadSchedule()
        {
            var query = new List<string>();
            if (AllClasses.IsChecked != true && Selected(ClassBox) > 0) query.Add("classId="+Selected(ClassBox));
            if (AllSubjects.IsChecked != true && Selected(SubjectBox) > 0) query.Add("subjectId="+Selected(SubjectBox));
            if (Selected(WeekdayBox) > 0) query.Add("dayOfWeek="+Selected(WeekdayBox));
            if (admin && Selected(TeacherBox) > 0) query.Add("teacherId="+Selected(TeacherBox));
            var rows = await api.Rows("teacher/schedule?"+string.Join("&",query));
            foreach (var row in rows) row["weekday"] = Weekdays[row.Id("dayOfWeek")-1];
            Columns(ScheduleGrid,("День","weekday"),("Урок","lessonNumber"),("Начало","startTime"),("Конец","endTime"),
                ("Класс","className"),("Предмет","subject"),("Учитель","teacher"),("Кабинет","room"));
            ScheduleGrid.ItemsSource = rows;
            Status.Text = rows.Count == 0 ? "Уроки по выбранным условиям отсутствуют." : "Уроков в расписании: "+rows.Count;
        }

        private async Task LoadGradebook()
        {
            if (!FromDate.SelectedDate.HasValue || !ToDate.SelectedDate.HasValue)
                throw new InvalidOperationException("Укажите обе границы периода.");
            var path = "teacher/gradebook?classId="+Selected(ClassBox)+"&subjectId="+Selected(SubjectBox)
                +"&from="+DateString(FromDate.SelectedDate.Value)+"&to="+DateString(ToDate.SelectedDate.Value);
            if (Selected(GradeTerm)>0) path += "&termId="+Selected(GradeTerm);
            var book = await api.Item(path);
            gradePupils = book.Get("students").AsRows();
            gradeLessons = book.Get("lessons").AsRows();
            gradeValues = book.Get("grades").AsRows();
            GradeGrid.Columns.Clear();
            AddColumn(GradeGrid,"Ученик","name",190);
            AddColumn(GradeGrid,"Средний","average",82,"F2");
            foreach (var lesson in gradeLessons)
            {
                var date = DateTime.Parse(lesson.Text("date"),CultureInfo.InvariantCulture);
                var key = "lesson"+lesson.Id();
                var column = AddColumn(GradeGrid,date.ToString("dd.MM")+" · "+lesson.Id("lessonNumber")+" ур.",key,94);
                var cellStyle = new Style(typeof(DataGridCell));
                var trigger = new DataTrigger { Binding = new Binding("["+key+"]"), Value = "—" };
                trigger.Setters.Add(new Setter(ForegroundProperty,System.Windows.Media.Brushes.SlateGray));
                cellStyle.Triggers.Add(trigger);
                column.CellStyle = cellStyle;
            }
            GradeGrid.FrozenColumnCount = 1;
            ApplySearch();
            Status.Text = gradeLessons.Count == 0 ? "За выбранный период уроков нет." : "Уроков в журнале: "+gradeLessons.Count;
        }

        private void Search_Changed(object sender, TextChangedEventArgs e)
        {
            if (signedIn && !busy) ApplySearch();
        }
        private void ApplySearch()
        {
            var text = SearchPupil.Text.Trim();
            var rows = gradePupils.Where(p=>p.Text("name").IndexOf(text,StringComparison.CurrentCultureIgnoreCase)>=0)
                .Select(p=>
                {
                    var row = new Row(p);
                    var marks = gradeValues.Where(g=>g.Id("studentId")==p.Id()).ToDictionary(g=>g.Id("lessonDateId"));
                    row["average"] = marks.Count == 0 ? null : (object)marks.Values.Average(m=>m.Id("value"));
                    foreach (var lesson in gradeLessons)
                        row["lesson"+lesson.Id()] = marks.TryGetValue(lesson.Id(),out var grade) ? grade.Text("value") : "—";
                    return row;
                }).ToList();
            GradeGrid.ItemsSource = rows;
        }

        private string FinalPath => "teacher/final-grades?classId="+Selected(ClassBox)+"&subjectId="+Selected(SubjectBox)
            +(Selected(FinalTerm)>0 ? "&termId="+Selected(FinalTerm) : "");

        private async Task LoadFinal()
        {
            var rows = await api.Rows(FinalPath);
            foreach (var row in rows) row["adjusted"] = row.Get("isOverride") is bool value && value ? "Да" : "";
            FinalGrid.Columns.Clear();
            AddColumn(FinalGrid,"Ученик","name",195);
            AddColumn(FinalGrid,"Средний","average",85,"F2");
            AddColumn(FinalGrid,"Рекомендация","recommended",110);
            AddColumn(FinalGrid,"Утверждено","finalValue",110);
            AddColumn(FinalGrid,"Вручную","adjusted",88);
            AddColumn(FinalGrid,"Комментарий","comment",170);
            FinalGrid.ItemsSource = rows;
            Status.Text = rows.Count == 0 ? "В классе пока нет учеников." : "Учеников в ведомости: "+rows.Count;
        }

        private Row CurrentDirectory => directories.FirstOrDefault(x=>x.Text("key")==Convert.ToString(DirectoryBox.SelectedValue));

        private async Task LoadDirectory()
        {
            var dir = CurrentDirectory;
            if (dir == null) return;
            var rows = await api.Rows("admin/"+dir.Text("key"));
            var columns = dir.Get("fields").AsRows().Where(x=>x.Text("kind")!="password")
                .Select(x=>(x.Text("label"),char.ToLowerInvariant(x.Text("key")[0])+x.Text("key").Substring(1))).ToArray();
            foreach (var row in rows)
                foreach (var field in dir.Get("fields").AsRows())
                {
                    var key = char.ToLowerInvariant(field.Text("key")[0])+field.Text("key").Substring(1);
                    if (field.Text("kind")=="choice" && row.Get(key) != null)
                    {
                        var choice = Choices(lookups.Get(field.Text("options")).AsRows()).FirstOrDefault(c=>Equals(c.Id,row.Get(key)));
                        row[key+"Label"] = choice?.Name;
                    }
                    if (field.Text("kind")=="date" && row.Text(key).Length>=10) row[key+"Label"] = row.Text(key).Substring(0,10);
                    if (field.Text("kind")=="bool" && row.Get(key) is bool yes) row[key+"Label"] = yes ? "Да" : "Нет";
                }
            Columns(DirectoryGrid,columns.Select(c => (c.Item1,rows.FirstOrDefault()?.ContainsKey(c.Item2+"Label")==true ? c.Item2+"Label" : c.Item2)).ToArray());
            DirectoryGrid.ItemsSource = rows;
            Status.Text = "Записей в справочнике: "+rows.Count;
        }

        private static List<Choice> Choices(List<Row> rows, string key = "id") => rows.Select(r=>new Choice(r.Get(key),r.Text("name"))).ToList();
        private static List<Choice> WithFirst(string caption,List<Choice> choices,object id = null) =>
            new[] {new Choice(id,caption)}.Concat(choices).ToList();
        private static void Columns(DataGrid grid, params (string Caption,string Key)[] fields)
        {
            grid.Columns.Clear();
            foreach (var field in fields) AddColumn(grid,field.Caption,field.Key);
        }
        private static DataGridTextColumn AddColumn(DataGrid grid,string title,string key,double? width=null,string format=null)
        {
            var binding = new Binding("["+key+"]") { TargetNullValue = "—", Mode = BindingMode.OneWay };
            if (format != null) binding.StringFormat = format;
            var column = new DataGridTextColumn
            {
                Header = title, Binding = binding, SortMemberPath = key, MinWidth = 63,
                Width = width.HasValue ? new DataGridLength(width.Value) : DataGridLength.SizeToCells
            };
            grid.Columns.Add(column);
            return column;
        }
        private static void SortGrid(object sender, DataGridSortingEventArgs e)
        {
            e.Handled = true;
            var grid = (DataGrid)sender;
            if (!(grid.ItemsSource is List<Row> rows)) return;
            var key = e.Column.SortMemberPath;
            bool descending = e.Column.SortDirection == ListSortDirection.Ascending;
            var ordered = descending ? rows.OrderByDescending(row=>row.Get(key)) : rows.OrderBy(row=>row.Get(key));
            grid.ItemsSource = ordered.ToList();
            foreach (var c in grid.Columns) c.SortDirection = null;
            e.Column.SortDirection = descending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        }
    }
}
