import {readFile} from "node:fs/promises";
import {randomBytes} from "node:crypto";
import assert from "node:assert/strict";

const credentials = Object.fromEntries((await readFile(process.argv[2],"utf8")).split(/\r?\n/)
  .map(line => line.match(/^([a-z0-9]+)\s+([A-F0-9]{18})$/)).filter(Boolean).map(match => [match[1],match[2]]));
const root = process.env.DIARY_URL || "http://localhost:5090";
async function call(path,{method="GET", token, data, status=200}={}) {
  const headers = {};
  if (token) headers.Authorization = "Bearer "+token;
  if (data) headers["Content-Type"] = "application/json";
  const res = await fetch(root+"/api/"+path,{method,headers,body:data ? JSON.stringify(data):undefined});
  const text = await res.text();
  assert(text,"Пустой ответ "+res.status+" для "+method+" "+path);
  const body = JSON.parse(text);
  assert.equal(res.status,status,method+" "+path+" "+(body?.error || ""));
  return body;
}

const login = async (name,password=credentials[name]) =>
  (await call("auth/login",{method:"POST",data:{login:name,password}})).token;
const teacher = await login("teacher");
const student = await login("student");
const parent = await login("parent");
const admin = await login("admin");
const [mine] = await call("students/my",{token:student});
const children = await call("students/my",{token:parent});
assert.equal(children.length,2);
const spurious = mine.id+100000;
await call("students/"+spurious+"/schedule",{token:student,status:403});
await call("students/"+spurious+"/grades/current",{token:parent,status:403});
await call("students/my",{status:401});
await call("admin/users",{token:teacher,status:403});
await call("auth/login",{method:"POST",data:{login:"missing",password:"invalid"},status:401});

const teachersClasses = await call("teacher/classes",{token:teacher});
assert(teachersClasses.some(k=>k.id===mine.classId));
const subjects = await call("teacher/subjects?classId="+mine.classId,{token:teacher});
assert.deepEqual(new Set(subjects.map(s=>s.name)),new Set(["Математика","Информатика"]));
const allowed = subjects.find(x=>x.name==="Математика");
const periods = await call("teacher/terms?classId="+mine.classId,{token:teacher});
assert.equal(periods.length,4);
const first = periods[0];
const from = first.startDate.slice(0,10), to = first.endDate.slice(0,10);
const journalPath = "teacher/gradebook?classId="+mine.classId+"&subjectId="+allowed.id+"&from="+from+"&to="+to;
const book = await call(journalPath,{token:teacher});
assert(book.students.some(x=>x.id===mine.id));
const lesson = book.lessons.find(x=>!book.grades.some(g=>g.studentId===mine.id && g.lessonDateId===x.id));
assert(lesson);
const grade = {studentId:mine.id,lessonDateId:lesson.id,value:5,comment:"Проверка общей базы"};
const created = await call("teacher/grades",{token:teacher,method:"POST",data:grade});
let visible = await call("students/"+mine.id+"/grades/current?from="+from+"&to="+to,{token:student});
assert(visible.some(g=>g.id===created.id && g.value===5 && g.comment===grade.comment));
await call("teacher/grades/"+created.id,{token:teacher,method:"PUT",data:{...grade,value:4}});
visible = await call("students/"+mine.id+"/grades/current?from="+from+"&to="+to,{token:parent});
assert(visible.some(g=>g.id===created.id && g.value===4));
await call("teacher/grades/"+created.id,{token:teacher,method:"DELETE"});

const finalBody = {studentId:mine.id,classId:mine.classId,subjectId:allowed.id,termId:first.id,value:5};
await call("teacher/final-grades",{token:teacher,method:"PUT",data:finalBody});
await call("teacher/final-grades",{token:teacher,method:"PUT",data:{...finalBody,termId:null,value:null}});
const finals = await call("students/"+mine.id+"/grades/final",{token:student});
assert(finals.results.some(g=>g.subjectId===allowed.id && g.termId===first.id && g.finalValue===5));
assert(finals.results.some(g=>g.subjectId===allowed.id && g.isAnnual && g.finalValue===5));

const firstLessons = await call("students/"+mine.id+"/schedule?from="+from+"&to="+from,{token:student});
assert(Array.isArray(firstLessons));
const schedules = await call("teacher/schedule?classId="+mine.classId,{token:teacher});
const entry = schedules.find(s=>s.subjectId===allowed.id);
await call("teacher/schedule",{method:"POST",token:teacher,data:entry,status:400});
const fresh = await call("teacher/schedule",{method:"POST",token:teacher,data:{
  ...entry,dayOfWeek:7,lessonNumber:1,startTime:"15:30",endTime:"16:15",room:"Тестовый"
}});
await call("teacher/schedule/"+fresh.id,{method:"DELETE",token:teacher});
const fields = await call("admin/lookups",{token:admin});
const forbiddenSubject = fields.subjects.find(x=>!subjects.some(s=>s.id===x.id));
await call(journalPath.replace("subjectId="+allowed.id,"subjectId="+forbiddenSubject.id),{token:teacher,status:403});
const group = await call("admin/classes",{token:admin,method:"POST",data:{Name:"8В",AcademicYearId:mine.academicYearId}});
const subject = await call("admin/subjects",{token:admin,method:"POST",data:{Name:"География"}});
const suffix = randomBytes(3).toString("hex");
const password = randomBytes(12).toString("hex");
const createdUser = {};
for (const role of ["Teacher","Student","Parent"]) {
  const loginName = role.toLowerCase()+"."+suffix;
  createdUser[role] = await call("admin/users",{method:"POST",token:admin,data:{
    Login:loginName,Role:role,LastName:"Тестов",FirstName:"Александр",IsActive:true,ClassId:group.id,Password:password
  }});
}
const updated = await call("admin/lookups",{token:admin});
const newTeacher = updated.teachers.find(x=>!fields.teachers.some(t=>t.id===x.id));
const newStudent = updated.students.find(x=>!fields.students.some(s=>s.id===x.id));
await call("admin/assignments",{method:"POST",token:admin,data:{TeacherId:newTeacher.id,ClassId:group.id,SubjectId:subject.id}});
await call("admin/links",{method:"POST",token:admin,data:{ParentId:createdUser.Parent.id,StudentId:newStudent.id,Relation:"Родитель"}});
await call("admin/schedule",{method:"POST",token:admin,data:{
  classId:group.id,subjectId:subject.id,teacherId:newTeacher.id,dayOfWeek:1,lessonNumber:1,startTime:"08:30",endTime:"09:15",room:"207"
}});
await call("auth/logout",{token:student,method:"POST"});
await call("auth/me",{token:student,status:401});
console.log("Проверены роли, расписание, прямое отображение оценок, четвертные и годовые итоги, администрирование и отзыв сеанса.");
