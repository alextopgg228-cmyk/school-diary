export const subjects = [
  {id: 1, name: "Математика", teacher: "Белова Елена Викторовна", room: "204"},
  {id: 2, name: "Русский язык", teacher: "Миронов Павел Олегович", room: "107"},
  {id: 3, name: "История", teacher: "Рощина Ирина Павловна", room: "206"},
  {id: 4, name: "Информатика", teacher: "Белова Елена Викторовна", room: "312"},
  {id: 5, name: "Литература", teacher: "Миронов Павел Олегович", room: "107"}
];
const week = [[1,2,4],[3,5,1],[2,1,3],[4,2,5],[1,2,3],[],[]];
const times = [["08:30","09:15"],["09:25","10:10"],["10:25","11:10"]];
const today = new Date();
const firstYear = today.getMonth() >= 8 ? today.getFullYear() : today.getFullYear()-1;
const year = firstYear + "/" + (firstYear+1);
export const pupils = [
  {id: 1, name: "Лебедева Анна", className: "7А", academicYear: year},
  {id: 2, name: "Лебедев Даниил", className: "7Б", academicYear: year}
];
export const demoPeople = {
  Student: {name: "Лебедева Анна", role: "Student"},
  Parent: {name: "Лебедева Виктория", role: "Parent"}
};
export const terms = [
  {id: 1, name: "1 четверть", startDate: firstYear+"-09-01", endDate: firstYear+"-10-31"},
  {id: 2, name: "2 четверть", startDate: firstYear+"-11-01", endDate: firstYear+"-12-31"},
  {id: 3, name: "3 четверть", startDate: (firstYear+1)+"-01-01", endDate: (firstYear+1)+"-03-31"},
  {id: 4, name: "4 четверть", startDate: (firstYear+1)+"-04-01", endDate: (firstYear+1)+"-08-31"}
];
export const dayKey = date => [
  date.getFullYear(), String(date.getMonth()+1).padStart(2,"0"), String(date.getDate()).padStart(2,"0")
].join("-");
export const fromKey = key => new Date(key.slice(0,10)+"T12:00:00");
export const shift = (date, offset) => new Date(date.getFullYear(), date.getMonth(), date.getDate()+offset, 12);

function lessons(date, pupil) {
  const index = (date.getDay()+6)%7;
  const ids = pupil === 1 ? week[index] : [...week[index]].reverse();
  return ids.map((id, i) => {
    const subject = subjects.find(x => x.id === id);
    return {
      date: dayKey(date), lessonNumber: i+1, startTime: times[i][0], endTime: times[i][1],
      subjectId: id, subject: subject.name, teacher: subject.teacher, room: subject.room
    };
  });
}

export function demoSchedule(from, to, pupil) {
  const result = [];
  for (let date = fromKey(from); dayKey(date) <= to; date = shift(date,1)) result.push(...lessons(date,pupil));
  return result;
}

function marks(pupil) {
  return Array.from({length: 32}, (_, i) => shift(today, -i)).flatMap((date, offset) =>
    lessons(date,pupil).filter((_, i) => (offset+i)%3 === 0).map(x => ({
      ...x, value: 3+(offset+x.lessonNumber+pupil)%3, comment: ["Классная работа","Устный ответ","Самостоятельная работа"][offset%3]
    })));
}

export function demoGrades(filters, pupil) {
  const term = terms.find(x => x.id === Number(filters.termId));
  const selected = marks(pupil).filter(g =>
    (!filters.subjectId || g.subjectId === Number(filters.subjectId)) &&
    (!filters.from || g.date >= filters.from) && (!filters.to || g.date <= filters.to) &&
    (!term || (term.startDate <= g.date && g.date <= term.endDate)));
  return selected.map(g => {
    const group = selected.filter(m => m.subjectId === g.subjectId);
    return {...g, average: group.reduce((sum,m) => sum+m.value,0)/group.length};
  });
}

export function demoFinal(pupil) {
  const results = subjects.flatMap(s => [1,2,3,4,null].map((termId, index) => ({
    subjectId: s.id, termId, isAnnual: termId === null, finalValue: 3+(index+s.id+pupil)%3
  })));
  const list = subjects.map(s => {
    const marksForSubject = marks(pupil).filter(g => g.subjectId === s.id);
    return {id: s.id, name: s.name, average: marksForSubject.length
      ? marksForSubject.reduce((sum,g) => sum+g.value,0)/marksForSubject.length : null};
  });
  return {terms, subjects: list, results};
}
