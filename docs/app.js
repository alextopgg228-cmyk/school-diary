import { dayKey, fromKey, shift, demoFinal, demoGrades, demoSchedule, demoPeople, pupils } from "./demo.js";

const main = document.querySelector("#content");
const profile = document.querySelector("#profile");
const navigation = document.querySelector(".navigation");
const labels = {schedule: "Расписание", current: "Текущие оценки", final: "Итоговые оценки"};
const roles = {Student: "Ученик", Parent: "Родитель"};
const days = ["Понедельник","Вторник","Среда","Четверг","Пятница","Суббота","Воскресенье"];
const shortDays = ["Пн","Вт","Ср","Чт","Пт","Сб","Вс"];
const today = fromKey(dayKey(new Date()));
const monday = date => shift(date,-((date.getDay()+6)%7));
const shortDate = new Intl.DateTimeFormat("ru",{day:"2-digit",month:"2-digit"});
const fullDate = new Intl.DateTimeFormat("ru",{day:"numeric",month:"long"});
const avg = new Intl.NumberFormat("ru",{minimumFractionDigits:2,maximumFractionDigits:2});
const api = (window.SCHOOL_DIARY_API || "").replace(/\/$/,"");
const state = {
  demo: false, token: sessionStorage.getItem("diary.session"), actor: null, kids: [], kid: null,
  week: monday(today), selectedDay: today, oneDay: false, finalTab: "all", filters: {}
};
let revision = 0;
const escape = value => String(value ?? "").replace(/[&<>"']/g,c => ({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"}[c]));
const page = () => Object.hasOwn(labels,location.hash.slice(1)) ? location.hash.slice(1) : "schedule";
const rowDate = date => date.slice(0,10);
const mean = n => n == null ? "—" : avg.format(n);
const mark = n => n == null ? '<span class="neutral">—</span>' :
  '<span class="grade grade-'+Number(n)+'">'+escape(n)+'</span>';
const empty = text => '<p class="empty">'+escape(text)+'</p>';

async function request(path, {method = "GET", data, token = state.token} = {}) {
  const headers = {};
  if (token) headers.Authorization = "Bearer "+token;
  if (data) headers["Content-Type"] = "application/json";
  const response = await fetch(api+"/api/"+path,{method,headers,cache:"no-store",body:data ? JSON.stringify(data):undefined});
  const body = await response.json().catch(() => null);
  if (!response.ok || !body) {
    const error = new Error(body?.error || "Сервер недоступен. Повторите попытку.");
    error.status = response.status;
    throw error;
  }
  return body;
}

function setKids(kids) {
  state.kids = kids;
  state.kid = kids.find(k => k.id === state.kid?.id) || kids[0] || null;
}

function resetPage() {
  state.filters = {};
  state.week = monday(today);
  state.selectedDay = today;
  state.oneDay = false;
  state.finalTab = "all";
}

function setDemoRole(role) {
  state.actor = demoPeople[role];
  if (role === "Student") state.kid = null;
  setKids(role === "Student" ? pupils.slice(0,1) : pupils);
  resetPage();
}

function profileView() {
  navigation.hidden = !state.actor;
  navigation.querySelectorAll("[data-page]").forEach(a => {
    if (a.dataset.page === page()) a.setAttribute("aria-current","page");
    else a.removeAttribute("aria-current");
  });
  if (!state.actor) { profile.replaceChildren(); return; }
  const {name,role} = state.actor;
  const initials = name.split(/\s+/).slice(0,2).map(p=>p[0]).join("");
  profile.innerHTML = '<div class="avatar" aria-hidden="true">'+escape(initials)+'</div><div class="profile-info"><strong>'+
    escape(name)+'</strong><small>'+roles[role]+(state.demo ? ' · Демо' : '')+'</small></div>'+
    (state.demo
      ? '<button class="button" type="button" data-action="role">'+(role==="Student"?"Войти как родитель":"Войти как ученик")+'</button>'
      : '<button class="button" type="button" data-action="logout">Выйти</button>');
}

function heading(title) {
  const kid = state.kid;
  const meta = kid ? kid.className+' класс · '+kid.academicYear+' учебный год' : "";
  return '<header class="page-heading"><div><p class="eyebrow">'+escape(meta)+'</p><h1>'+title+'</h1></div>'+
    (state.actor.role === "Parent" && state.kids.length
      ? '<label class="field">Ученик<select id="pupil">'+state.kids.map(x =>
        '<option value="'+x.id+'" '+(x.id === kid?.id ? 'selected':'')+'>'+escape(x.name)+' · '+escape(x.className)+'</option>').join("")+'</select></label>'
      : '')+'</header>';
}

function signIn() {
  main.innerHTML = '<section class="login"><h1>Вход в дневник</h1><p>Для учеников и родителей</p>'+
    '<form id="signin"><label class="field">Логин<input name="login" autocomplete="username" required maxlength="64"></label>'+
    '<label class="field">Пароль<input type="password" name="password" autocomplete="current-password" required maxlength="128"></label>'+
    '<button class="button primary" type="submit">Войти</button><p class="error" role="alert" hidden></p></form></section>';
}

function weekView() {
  const first = state.week;
  const last = shift(first,6);
  const dates = Array.from({length:7},(_,i)=>shift(first,i));
  const range = shortDate.formatRange(first,last);
  const calendar = '<section class="week" aria-label="Выбор даты"><div class="week-tools"><h2>'+escape(range+' '+last.getFullYear())+
    '</h2><div class="week-actions"><button class="button prev" type="button" data-action="prev" aria-label="Предыдущая неделя"><i class="chevron"></i></button>'+
    '<button class="button" type="button" data-action="today">Сегодня</button><button class="button next" type="button" data-action="next" aria-label="Следующая неделя"><i class="chevron"></i></button></div></div>'+
    '<div class="days">'+dates.map((d,i)=>'<button class="day-button" type="button" data-day="'+dayKey(d)+'" aria-label="'+days[i]+', '+fullDate.format(d)+
      '" aria-pressed="'+(state.oneDay && dayKey(state.selectedDay) === dayKey(d))+'" '+(dayKey(d)===dayKey(today)?'aria-current="date"':'')+
      '><span class="weekday">'+shortDays[i]+'</span><span class="number">'+d.getDate()+'</span></button>').join("")+'</div></section>';
  const switches = '<div class="mode"><button class="button" type="button" data-action="week" aria-pressed="'+!state.oneDay+
    '">Вся неделя</button><button class="button" type="button" data-action="day" aria-pressed="'+state.oneDay+'">Один день</button></div>';
  return {controls: calendar+switches, dates: state.oneDay ? [state.selectedDay] : dates};
}

function lessonCard(date, lessons) {
  const title = days[(date.getDay()+6)%7];
  const count = lessons.length;
  const endings = new Intl.PluralRules("ru").select(count);
  const header = '<div class="day-head"><h2>'+title+'</h2><span class="date">'+fullDate.format(date)+'</span>'+
    (count ? '<span class="count">'+count+' '+({one:"урок",few:"урока",many:"уроков"}[endings] || "урока")+'</span>' : '')+'</div>';
  const table = '<div class="table-wrap"><table class="lesson-table" aria-label="Уроки на '+fullDate.format(date)+
    '"><thead><tr><th class="number-col">№</th><th class="time-col">Время</th><th>Предмет</th><th class="teacher-col">Учитель</th>'+
    '<th class="room-col">Каб.</th></tr></thead><tbody>'+lessons.map(l =>
      '<tr><td class="lesson-number-cell"><span class="lesson-number">'+escape(l.lessonNumber)+'</span></td>'+
      '<td class="lesson-time">'+escape(l.startTime)+'–'+escape(l.endTime)+'</td><td class="subject">'+escape(l.subject)+
      '<span class="teacher-mobile">'+escape(l.teacher)+'</span></td><td class="teacher">'+escape(l.teacher)+
      '</td><td class="room">'+escape(l.room)+'</td></tr>').join("")+'</tbody></table></div>';
  return '<section class="day-card">'+header+(count ? table : empty("Нет занятий"))+'</section>';
}

function selectField(label, key, all, items) {
  return '<label class="field">'+label+'<select name="'+key+'"><option value="">'+all+'</option>'+
    items.map(i => '<option value="'+i.id+'" '+(String(i.id) === state.filters[key] ? "selected" : "")+'>'+escape(i.name)+'</option>').join("")+
    '</select></label>';
}

function currentControls(final) {
  return '<form id="filters" class="filters">'+selectField("Предмет","subjectId","Все предметы",final.subjects)+
    selectField("Четверть","termId","Все четверти",final.terms)+
    '<label class="field">С даты<input name="from" type="date" value="'+escape(state.filters.from)+'"></label>'+
    '<label class="field">По дату<input name="to" type="date" value="'+escape(state.filters.to)+'"></label>'+
    '<button class="button primary" type="submit">Применить</button><button class="button" type="button" data-action="reset">Сбросить</button></form>';
}

function currentTable(rows) {
  if (!rows.length) return empty("За выбранный период оценок нет.");
  return '<div class="table-ui table-wrap"><table class="current-table" aria-label="Текущие оценки"><thead><tr>'+
    '<th>Дата</th><th>Предмет</th><th class="center">Оценка</th><th>Комментарий</th><th class="center">Средний балл</th></tr></thead><tbody>'+
    rows.map(g=>'<tr><td>'+shortDate.format(fromKey(g.date))+'</td><td class="subject">'+escape(g.subject)+
      '</td><td class="center">'+mark(g.value)+'</td><td>'+escape(g.comment || "—")+'</td><td class="center">'+mean(g.average)+'</td></tr>').join("")+
    '</tbody></table></div>';
}

function finalTable({terms,subjects,results}) {
  const tab = state.finalTab;
  const tabs = '<div class="mode" aria-label="Период оценки">'+[["all","Все"],["terms","По четвертям"],["annual","За год"]]
    .map(([key,title])=>'<button class="button" type="button" data-final="'+key+'" aria-pressed="'+(tab === key)+'">'+title+'</button>').join("")+'</div>';
  const columns = tab === "annual" ? [] : terms;
  const cell = (s,term) => '<td class="center">'+mark(results.find(f=>f.subjectId===s.id && f.termId===term)?.finalValue)+'</td>';
  return tabs + (subjects.length ? '<div class="table-ui table-wrap"><table class="final-table" aria-label="Итоговые оценки"><thead><tr>'+
    '<th scope="col">Предмет</th>'+columns.map(t=>'<th class="center" scope="col">'+escape(t.name)+'</th>').join("")+
    (tab!=="terms" ? '<th class="center" scope="col">Годовая</th>' : '')+
    '<th class="center" scope="col">Средний балл</th></tr></thead><tbody>'+subjects.map(s=>'<tr><th class="subject" scope="row">'+
    escape(s.name)+'</th>'+columns.map(t=>cell(s,t.id)).join("")+(tab!=="terms" ? cell(s,null) : '')+
    '<td class="center">'+mean(s.average)+'</td></tr>').join("")+'</tbody></table></div>' : empty("Предметов пока нет."));
}

async function render(focus = null) {
  const version = ++revision;
  profileView();
  if (!state.actor) { signIn(); return; }
  const current = page();
  document.title = labels[current]+" · Школьный дневник";
  const title = heading(labels[current]);
  if (!state.kid) { main.innerHTML = title+empty("В кабинете пока нет данных ученика. Обратитесь к администратору."); return; }
  const id = state.kid.id;
  const base = "students/"+id;
  // Keep the focused control while a network response is pending.
  main.setAttribute("aria-busy","true");
  try {
    let content;
    if (current === "schedule") {
      const {controls,dates} = weekView();
      const from = dayKey(dates[0]), to = dayKey(dates.at(-1));
      const rows = state.demo ? demoSchedule(from,to,id) : await request(base+"/schedule?"+new URLSearchParams({from,to}));
      content = controls+dates.map(d=>lessonCard(d,rows.filter(l=>rowDate(l.date)===dayKey(d)))).join("");
    } else {
      const final = state.demo ? demoFinal(id) : await request(base+"/grades/final");
      if (current === "current") {
        const parameters = new URLSearchParams(Object.entries(state.filters).filter(([,v])=>v));
        const rows = state.demo ? demoGrades(state.filters,id) : await request(base+"/grades/current?"+parameters);
        content = currentControls(final)+currentTable(rows);
      } else content = finalTable(final);
    }
    if (version === revision) main.innerHTML = title+content;
  } catch (error) {
    if (version !== revision) return;
    if (error.status === 401) { clearSession(); profileView(); signIn(); return; }
    const controls = current === "schedule" ? weekView().controls : '<button class="button" type="button" data-action="reset">Сбросить фильтры</button>';
    main.innerHTML = title+controls+'<p class="error" role="alert">'+escape(error.message)+'</p>';
  } finally {
    if (version === revision) { main.removeAttribute("aria-busy"); if (focus) main.querySelector(focus)?.focus(); }
  }
}

function clearSession() {
  state.actor = null;
  state.token = null;
  setKids([]);
  resetPage();
  sessionStorage.removeItem("diary.session");
}

async function start() {
  if (!api && /\.github\.io$/i.test(location.hostname)) {
    state.demo = true;
  } else if (!api) {
    try { await request("config",{token:null}); }
    catch { state.demo = true; }
  }
  if (state.demo) setDemoRole("Student");
  else if (state.token) {
    try {
      const actor = await request("auth/me");
      if (!roles[actor.role]) throw new Error("Выберите учётную запись ученика или родителя.");
      const kids = await request("students/my");
      state.actor = actor;
      setKids(kids);
    } catch { clearSession(); }
  }
  await render();
}

window.addEventListener("hashchange",()=>render());
profile.addEventListener("click",async event=>{
  const button = event.target.closest("[data-action]");
  if (!button) return;
  if (button.dataset.action==="role") { setDemoRole(state.actor.role==="Student" ? "Parent" : "Student"); await render(); }
  if (button.dataset.action==="logout") {
    button.disabled = true;
    try {
      await request("auth/logout",{method:"POST"});
      clearSession();
      await render();
    } catch (error) {
      if (error.status === 401) { clearSession(); await render(); return; }
      button.disabled = false;
      const previous = main.querySelector(".error");
      if (previous) previous.remove();
      main.insertAdjacentHTML("afterbegin",'<p class="error" role="alert">'+escape(error.message)+'</p>');
    }
  }
});
main.addEventListener("click",event=>{
  const button = event.target.closest("button");
  if (!button) return;
  const {action,day,final} = button.dataset;
  if (final) { state.finalTab = final; render('[data-final="'+final+'"]'); return; }
  if (day) { state.selectedDay = fromKey(day); state.oneDay = true; render('[data-day="'+day+'"]'); return; }
  if (!action) return;
  if (action==="prev" || action==="next") {
    const offset = action==="prev" ? -7 : 7;
    state.week = shift(state.week,offset);
    state.selectedDay = shift(state.selectedDay,offset);
  }
  if (action==="today") { state.week = monday(today); state.selectedDay = today; state.oneDay = true; }
  if (action==="week") state.oneDay = false;
  if (action==="day") state.oneDay = true;
  if (action==="reset") state.filters = {};
  render('[data-action="'+action+'"]');
});
main.addEventListener("change",event=>{
  if (event.target.id !== "pupil") return;
  state.kid = state.kids.find(x=>x.id === Number(event.target.value));
  resetPage();
  render("#pupil");
});
main.addEventListener("submit",async event=>{
  event.preventDefault();
  const form = event.target;
  const values = Object.fromEntries(new FormData(form));
  if (form.id==="filters") { state.filters = values; render('#filters button[type="submit"]'); return; }
  if (form.id !== "signin") return;
  const button = form.querySelector("button");
  const error = form.querySelector(".error");
  button.disabled = true;
  error.hidden = true;
  let token;
  try {
    const actor = await request("auth/login",{method:"POST",data:values,token:null});
    token = actor.token;
    if (!roles[actor.role]) throw new Error("Для входа на сайт используйте учётную запись ученика или родителя.");
    const kids = await request("students/my",{token});
    state.actor = actor;
    state.token = token;
    setKids(kids);
    sessionStorage.setItem("diary.session",token);
    await render();
  } catch (failure) {
    if (token) request("auth/logout",{method:"POST",token}).catch(()=>{});
    error.textContent = failure.message==="Failed to fetch" ? "Сервер недоступен. Повторите попытку." : failure.message;
    error.hidden = false;
    button.disabled = false;
  }
});
start();
