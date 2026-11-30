// Jyuno Native JS 런타임의 시간 명령어 (JyunoSdk 0.9.0, Jyuno 1.9.0의 datetime, timespan, JyunoCommandSetup.DateTime)
// 변환한 프로그램이 이 명령어를 쓸 때만 jyuno-runtime.js 다음에 들어감 (쓰지 않는 프로그램은 전과 같은 코드, 같은 크기)
// jyuno-runtime.js의 값 표현과 도우미(JStruct, JConst, OPS, str, show, err, nullError, tryInt, tryReal, D 등)를 씀

// ───────────── 시간 (Jyuno 1.9.0의 DateTimeCommands.cs) ─────────────
// datetime, timespan은 C#의 DateTime, TimeSpan을 옮긴 내장 구조체 값 (struct 줄이 없는 구조체, $line은 인터프리터처럼 -2, -3)
// - 틱(100나노초)은 BigInt로 정확하게 계산하고, 필드(year, ticks 등)는 읽을 때 상수(JConst)로 만듦 (값을 바꿀수 없음, d.year = 1은 상수 오류)
// - 함수(adddays 등)와 다시 정의한 연산자(+, -, *, /, ==, <)는 프로토타입의 구조체 함수 ('f_' + 이름, OPS[기호])
// - 값을 바꿀수 없으므로 복사($copy)는 같은 값을 돌려줌 (인터프리터도 연산자 함수를 부를때 복사하지 않음)
// - 지역 시간(local)은 JS의 Date(실행하는 컴퓨터/브라우저의 시간대)로 바꿈. .NET처럼 서머타임이 끝나 두번 있는 시각은 표준시로,
//   시작해서 없는 시각은 표준시 오프셋으로 보고, tolocal로 만든 서머타임 쪽 시각은 그 사실을 기억함 (C#의 DateTime 내부 플래그)
// - 서식(tostring)과 읽기(parse)는 .NET의 InvariantCulture 규칙. 형식 없는 datetime.parse는 자주 쓰는 형태만 읽음 (Native-JS-Restrictions.md)

const TPMS = 10000n, TPS = 10000000n, TPM = 600000000n, TPH = 36000000000n, TPD = 864000000000n;
const DT_MAX = 3155378975999999999n; // DateTime.MaxValue.Ticks
const TS_MIN = -9223372036854775808n, TS_MAX = 9223372036854775807n;
const EPOCH_TICKS = 621355968000000000n; // 1970-01-01 (유닉스 시간 0)
// 종류: C#의 DateTimeKind (Unspecified 0, Utc 1, Local 2) + 서머타임 쪽의 두번 있는 지역 시각 3 (Kind는 Local)
const KIND_NAMES = ['unspecified', 'utc', 'local', 'local'];
const DT_FIELDS = ['year', 'month', 'day', 'hour', 'minute', 'second', 'millisecond', 'ticks', 'kind', 'dayofweek', 'dayofyear'];
const TS_FIELDS = ['days', 'hours', 'minutes', 'seconds', 'milliseconds', 'ticks', 'totaldays', 'totalhours', 'totalminutes', 'totalseconds', 'totalmilliseconds'];
const DT_METHODS = ['add', 'subtract', 'addyears', 'addmonths', 'adddays', 'addhours', 'addminutes', 'addseconds', 'addmilliseconds', 'addticks',
  'date', 'timeofday', 'tolocal', 'touniversal', 'specifykind', 'tounixtimeseconds', 'tounixtimemilliseconds', 'tostring'];
const TS_METHODS = ['add', 'subtract', 'negate', 'duration', 'multiply', 'divide', 'tostring'];

// ── 오류 (DateTimeCommands.cs의 메시지, C# 예외 메시지는 .NET 그대로) ──
const NET_YMD = 'Year, Month, and Day parameters describe an un-representable DateTime.';
const NET_HMS = 'Hour, Minute, and Second parameters describe an un-representable DateTime.';
const NET_ARITH = (p) => `The added or subtracted value results in an un-representable DateTime. (Parameter '${p}')`;
const NET_TS_LONG = 'TimeSpan overflowed because the duration is too long.';
const NET_OVERFLOW = 'Arithmetic operation resulted in an overflow.';
const NET_FORMAT = 'Input string was not in a correct format.';
const NET_RANGE = (p, min, max, actual) => `Valid values are between ${min} and ${max}, inclusive. (Parameter '${p}')${actual === undefined ? '' : `\nActual value was ${actual}.`}`;
const NET_YEAR = "Year must be between 1 and 9999. (Parameter 'year')";
// guard: C#의 ArgumentException, OverflowException → 범위 오류, FormatException → 형식 오류
class NetFormatError extends Error {}
const rangeErr = (name, m) => err(`${name}: 값이 올바르지 않거나 범위를 벗어났습니다. (${m})`);
function guardFormat(name, f) {
  try { return f(); } catch (e) {
    if (e instanceof NetFormatError) throw err(`${name}: 형식 문자열이 올바르지 않습니다. (${e.message})`);
    throw e;
  }
}
const tooLong = (name) => err(`${name}: 시간 간격이 너무 깁니다.`);

// ── 인자 (DateTimeCommands.cs의 one, integer, int32, ticks_from, ticks_of) ──
const showArgs = (a) => (a.length === 1 ? show(a[0]) : a.map(show).join(' '));
function one(a, name) { if (a.length !== 1) throw err(`${name} 다음에는 값 하나가 와야 합니다.`); return a[0]; }
function integerArg(v, name) {
  if (v === null || v === undefined) throw nullError();
  const i = tryInt(v);
  if (i === undefined) throw err(`${name}: 정수가 필요합니다. ('${show(v)}')`);
  return BigInt(i);
}
function int32Arg(v, name) {
  const i = integerArg(v, name);
  if (i < -2147483648n || i > 2147483647n) throw err(`${name}: 값이 너무 큽니다. (${i})`);
  return Number(i);
}
// Math.Round (가장 가까운 짝수로)
function roundEven(x) {
  if (!Number.isFinite(x)) return x;
  const f = Math.floor(x), d = x - f;
  if (d > 0.5) return f + 1;
  if (d < 0.5) return f;
  return f % 2 === 0 ? f : f + 1;
}
function ticksOf(x, name) {
  x = roundEven(x);
  // (double)long.MaxValue는 2^63으로 올림되므로 같아도 범위 밖
  if (x !== x || x >= 9223372036854775808 || x < -9223372036854775808) throw err(`${name}: 시간 간격이 너무 길거나 숫자가 아닙니다.`);
  return BigInt(x);
}
// 시간의 양을 틱으로: 정수라면 정확하게, 실수라면 가장 가까운 틱으로
function ticksFrom(v, unit, name) {
  if (v === null || v === undefined) throw nullError();
  const i = tryInt(v);
  if (i !== undefined) {
    const t = BigInt(i) * unit;
    if (t > TS_MAX || t < TS_MIN) throw tooLong(name);
    return t;
  }
  const r = tryReal(v);
  if (r !== undefined) return ticksOf(r * Number(unit), name);
  throw err(`${name}: 숫자가 필요합니다. ('${show(v)}')`);
}
function parseKind(text, name) {
  switch (invariantCase(text, false)) {
    case 'local': return 2;
    case 'utc': return 1;
    case 'unspecified': return 0;
    default: throw err(`${name}: 종류는 'local', 'utc', 'unspecified' 중 하나여야 합니다. ("${text}")`);
  }
}

// ── 달력 (C#의 DateTime, 그레고리력) ──
const DAYS_TO_MONTH_365 = [0, 31, 59, 90, 120, 151, 181, 212, 243, 273, 304, 334, 365];
const DAYS_TO_MONTH_366 = [0, 31, 60, 91, 121, 152, 182, 213, 244, 274, 305, 335, 366];
const isLeap = (y) => y % 4 === 0 && (y % 100 !== 0 || y % 400 === 0);
const daysToYear = (y) => { const y1 = y - 1; return y1 * 365 + Math.floor(y1 / 4) - Math.floor(y1 / 100) + Math.floor(y1 / 400); };
const daysIn = (y, m) => (isLeap(y) ? DAYS_TO_MONTH_366 : DAYS_TO_MONTH_365)[m] - (isLeap(y) ? DAYS_TO_MONTH_366 : DAYS_TO_MONTH_365)[m - 1];
// 0001-01-01부터 지난 날 수 → [연, 월, 일, 연중 몇번째 날]
function civil(n) {
  const y400 = Math.floor(n / 146097); n -= y400 * 146097;
  let y100 = Math.floor(n / 36524); if (y100 === 4) y100 = 3; n -= y100 * 36524;
  const y4 = Math.floor(n / 1461); n -= y4 * 1461;
  let y1 = Math.floor(n / 365); if (y1 === 4) y1 = 3; n -= y1 * 365;
  const year = y400 * 400 + y100 * 100 + y4 * 4 + y1 + 1;
  const table = isLeap(year) ? DAYS_TO_MONTH_366 : DAYS_TO_MONTH_365;
  let m = 1;
  while (n >= table[m]) m++;
  return [year, m, n - table[m - 1] + 1, n + 1];
}
// 연월일 → 틱 (범위 밖이면 null)
function dateTicks(y, m, d) {
  if (y < 1 || y > 9999 || m < 1 || m > 12 || d < 1 || d > daysIn(y, m)) return null;
  return BigInt(daysToYear(y) + (isLeap(y) ? DAYS_TO_MONTH_366 : DAYS_TO_MONTH_365)[m - 1] + d - 1) * TPD;
}
function timeTicks(h, mi, s) {
  if (h < 0 || h >= 24 || mi < 0 || mi >= 60 || s < 0 || s >= 60) return null;
  return BigInt(h * 3600 + mi * 60 + s) * TPS;
}
// 틱 → 구성 요소 (날 수와 하루 안의 틱은 number로 충분)
function parts(t) {
  const days = Number(t / TPD), time = Number(t % TPD);
  const [year, month, day, dayOfYear] = civil(days);
  return {
    year, month, day, dayOfYear, dayOfWeek: (days + 1) % 7,
    hour: Math.floor(time / 36000000000), minute: Math.floor(time / 600000000) % 60, second: Math.floor(time / 10000000) % 60,
    millisecond: Math.floor(time / 10000) % 1000, fraction: time % 10000000,
  };
}

// ── 지역 시간 (TimeZoneInfo.Local): JS의 Date가 아는 실행 환경의 시간대 ──
// UTC 시각(밀리초)의 정확한 오프셋(밀리초): 옛 지방 평균시(LMT)처럼 초 단위가 있을수 있음
function exactOffsetAt(ms) {
  const d = new Date(ms), w = new Date(0);
  w.setUTCFullYear(d.getFullYear(), d.getMonth(), d.getDate());
  w.setUTCHours(d.getHours(), d.getMinutes(), d.getSeconds(), d.getMilliseconds());
  return w.getTime() - ms;
}
// 기준 오프셋 (TimeZoneInfo.BaseUtcOffset): 올해의 표준시 (1월 1일과 7월 1일 중 작은 오프셋)
let baseOffsetMs = null;
function baseOffset() {
  if (baseOffsetMs === null) {
    const y = new Date().getUTCFullYear();
    baseOffsetMs = Math.min(exactOffsetAt(Date.UTC(y, 0, 1)), exactOffsetAt(Date.UTC(y, 6, 1)));
  }
  return baseOffsetMs;
}
// UTC 시각(밀리초)의 오프셋(밀리초): .NET은 분 단위만 쓰고, 초가 있으면 기준 오프셋과의 차이를 분 단위로 버림
function utcOffsetAt(ms) {
  const d = new Date(ms);
  if (d.getSeconds() === d.getUTCSeconds()) return -Math.round(d.getTimezoneOffset()) * 60000;
  const base = baseOffset();
  return base + Math.trunc((exactOffsetAt(ms) - base) / 60000) * 60000;
}
const msOf = (t) => Number((t - EPOCH_TICKS) / TPMS) - (t < EPOCH_TICKS && (t - EPOCH_TICKS) % TPMS !== 0n ? 1 : 0);
// 지역 시각(틱)으로 가능한 오프셋들 (밀리초, 작은 것부터): 하나면 보통, 둘이면 두번 있는 시각, 없으면 없는 시각(서머타임 시작)
function localOffsets(t) {
  const L = msOf(t);
  const found = [];
  for (const probe of [L - 86400000, L, L + 86400000]) {
    const o = utcOffsetAt(probe);
    if (!found.includes(o) && utcOffsetAt(L - o) === o) found.push(o);
  }
  return found.sort((a, b) => a - b);
}
// 지역 시각의 오프셋 (TimeZoneInfo.GetUtcOffset): 두번 있는 시각은 표준시(작은 오프셋), 서머타임 쪽이라고 기억한 값(종류 3)은 큰 오프셋,
// 없는 시각은 표준시 오프셋 (그 앞의 오프셋)
function localOffset(t, kind) {
  const os = localOffsets(t);
  if (os.length === 0) { const L = msOf(t); return Math.min(utcOffsetAt(L - 86400000), utcOffsetAt(L + 86400000)); }
  return kind === 3 && os.length > 1 ? os[os.length - 1] : os[0];
}
const clampTicks = (t) => (t < 0n ? 0n : t > DT_MAX ? DT_MAX : t);
// UTC 틱 → 지역 시각의 [틱, 종류] (범위를 넘을수 있음): 두번 있는 시각의 서머타임 쪽이면 종류 3
function localFromUtc(t) {
  const o = utcOffsetAt(msOf(t));
  const l = t + BigInt(o) * TPMS;
  if (l < 0n || l > DT_MAX) return [l, 2];
  const os = localOffsets(l);
  return [l, os.length > 1 && o === os[os.length - 1] ? 3 : 2];
}
// ToLocalTime: 범위를 넘으면 최소/최대값
function toLocal(t) {
  const [l, k] = localFromUtc(t);
  return mkDT(clampTicks(l), k);
}
// 지역 시각 → UTC 틱 (ToUniversalTime, 범위를 넘으면 최소/최대값)
const toUtcTicks = (d) => clampTicks(d.$t - BigInt(localOffset(d.$t, d.$k)) * TPMS);
// new DateTimeOffset(d)의 UTC 틱 (unspecified는 local로 봄, 범위를 넘으면 오류)
function offsetUtcTicks(d, name) {
  if (d.$k === 1) return d.$t;
  const u = d.$t - BigInt(localOffset(d.$t, d.$k)) * TPMS;
  if (u < 0n || u > DT_MAX) throw rangeErr(name, "The UTC time represented when the offset is applied must be between year 0 and 10,000. (Parameter 'offset')");
  return u;
}
// DateTime.UtcNow (마이크로초까지)
function nowTicks() {
  const hasPerf = typeof performance === 'object' && performance && typeof performance.timeOrigin === 'number';
  const ms = hasPerf ? performance.timeOrigin + performance.now() : Date.now();
  return EPOCH_TICKS + BigInt(Math.floor(ms * 1000)) * 10n;
}

// ── 값 ──
// datetime: $t 틱(BigInt, 0 ~ DT_MAX), $k 종류(KIND_NAMES의 번호). 구성 요소는 처음 읽을 때 계산
class JDateTime extends JStruct {
  constructor(t, k) { super(); this.$t = t; this.$k = k; this.$p = null; }
  get $parts() { return this.$p ?? (this.$p = parts(this.$t)); }
  $copy() { return this; }
  $same(b) { return b instanceof JDateTime && b.$t === this.$t; }
  $text() { return dtFormat(this, 'yyyy-MM-dd HH:mm:ss.FFFFFFF'); }
}
// timespan: $t 틱(BigInt, long 범위)
class JTimeSpan extends JStruct {
  constructor(t) { super(); this.$t = t; }
  $copy() { return this; }
  $same(b) { return b instanceof JTimeSpan && b.$t === this.$t; }
  $text() { return tsStandard(this.$t, 'c'); }
}
const mkDT = (t, k) => new JDateTime(t, k);
const mkTS = (t) => new JTimeSpan(t);
// 구조체 값의 모양 (struct 줄이 없는 내장 구조체: 어느 프로그램/인터프리터에서 만들었든 같은 구조체)
function shape(cls, name, line, fields, getters) {
  const p = cls.prototype;
  p.$name = name;
  p.$line = line;
  p.$o = fields.map((f) => 'f_' + f);
  p.$jn = {};
  fields.forEach((f, i) => {
    p.$jn['f_' + f] = f;
    Object.defineProperty(p, 'f_' + f, { get() { return new JConst(getters[i](this)); }, configurable: true });
  });
}
shape(JDateTime, 'datetime', -2, DT_FIELDS, [
  (d) => d.$parts.year, (d) => d.$parts.month, (d) => d.$parts.day, (d) => d.$parts.hour, (d) => d.$parts.minute, (d) => d.$parts.second,
  (d) => d.$parts.millisecond, (d) => big2(d.$t), (d) => KIND_NAMES[d.$k], (d) => d.$parts.dayOfWeek, (d) => d.$parts.dayOfYear,
]);
// TimeSpan.TotalMilliseconds는 long 범위의 밀리초로 자름
const MAX_MS = 922337203685477;
shape(JTimeSpan, 'timespan', -3, TS_FIELDS, [
  (s) => Number(s.$t / TPD), (s) => Number(s.$t / TPH % 24n), (s) => Number(s.$t / TPM % 60n), (s) => Number(s.$t / TPS % 60n),
  (s) => Number(s.$t / TPMS % 1000n), (s) => big2(s.$t),
  (s) => D(Number(s.$t) / 864000000000), (s) => D(Number(s.$t) / 36000000000), (s) => D(Number(s.$t) / 600000000), (s) => D(Number(s.$t) / 10000000),
  (s) => D(Math.max(-MAX_MS, Math.min(MAX_MS, Number(s.$t) / 10000))),
]);
function method(cls, name, f) { Object.defineProperty(cls.prototype, name.length <= 2 ? OPS[name] : 'f_' + name, { value: f, writable: true, configurable: true }); }

// ── datetime의 함수와 연산자 ──
function addTicks(d, ticks, name) {
  const t = d.$t + ticks;
  if (t < 0n || t > DT_MAX) throw rangeErr(name, NET_ARITH('value'));
  return mkDT(t, d.$k);
}
function timespanOf(v, name) {
  if (v instanceof JTimeSpan) return v.$t;
  throw err(`${name}: timespan 값이 필요합니다. ('${show(v)}')`);
}
// d - datetime → timespan, d - timespan → datetime
function subtract(d, v, name) {
  if (v instanceof JDateTime) return mkTS(d.$t - v.$t);
  if (v instanceof JTimeSpan) {
    if (v.$t === TS_MIN) throw tooLong(name);
    return addTicks(d, -v.$t, name);
  }
  throw err(`datetime에서는 datetime 또는 timespan만 뺄수 있습니다. ('${show(v)}')`);
}
function formatOf(a, name) {
  if (a.length === 1 && typeof a[0] === 'string') return a[0];
  throw err(`${name} 다음에는 형식 문자열 하나만 올수 있습니다.`);
}
// 같은 시각의 다른 날짜 (AddYears, AddMonths: 그 달에 없는 날은 마지막 날)
function withDate(d, y, m, name, param) {
  if (y < 1 || y > 9999) throw rangeErr(name, NET_ARITH(param));
  return mkDT(dateTicks(y, m, Math.min(d.$parts.day, daysIn(y, m))) + d.$t % TPD, d.$k);
}
method(JDateTime, 'add', function (...a) { return addTicks(this, timespanOf(one(a, 'add'), 'add'), 'add'); });
method(JDateTime, 'subtract', function (...a) { return subtract(this, one(a, 'subtract'), 'subtract'); });
method(JDateTime, 'addyears', function (...a) {
  const n = int32Arg(one(a, 'addyears'), 'addyears');
  if (n < -10000 || n > 10000) throw rangeErr('addyears', "Years value must be between +/-10000. (Parameter 'value')");
  return withDate(this, this.$parts.year + n, this.$parts.month, 'addyears', 'value');
});
method(JDateTime, 'addmonths', function (...a) {
  const n = int32Arg(one(a, 'addmonths'), 'addmonths');
  if (n < -120000 || n > 120000) throw rangeErr('addmonths', "Months value must be between +/-120000. (Parameter 'months')");
  const total = this.$parts.year * 12 + this.$parts.month - 1 + n;
  const y = Math.floor(total / 12);
  return withDate(this, y, total - y * 12 + 1, 'addmonths', 'months');
});
for (const [unit, ticks] of [['days', TPD], ['hours', TPH], ['minutes', TPM], ['seconds', TPS], ['milliseconds', TPMS]]) {
  const name = 'add' + unit;
  method(JDateTime, name, function (...a) { return addTicks(this, ticksFrom(one(a, name), ticks, name), name); });
}
method(JDateTime, 'addticks', function (...a) { return addTicks(this, integerArg(one(a, 'addticks'), 'addticks'), 'addticks'); });
method(JDateTime, 'date', function () { return mkDT(this.$t - this.$t % TPD, this.$k); });
method(JDateTime, 'timeofday', function () { return mkTS(this.$t % TPD); });
method(JDateTime, 'tolocal', function () { return this.$k >= 2 ? this : toLocal(this.$t); });
method(JDateTime, 'touniversal', function () { return this.$k === 1 ? this : mkDT(toUtcTicks(this), 1); });
method(JDateTime, 'specifykind', function (...a) {
  const v = one(a, 'specifykind');
  if (typeof v !== 'string') throw err("specifykind 다음에는 종류('local', 'utc', 'unspecified')가 와야 합니다.");
  return mkDT(this.$t, parseKind(v, 'specifykind'));
});
// C#의 DateTimeOffset처럼 종류가 unspecified라면 local로 봄
method(JDateTime, 'tounixtimeseconds', function () { return big2(offsetUtcTicks(this, 'tounixtimeseconds') / TPS - 62135596800n); });
method(JDateTime, 'tounixtimemilliseconds', function () { return big2(offsetUtcTicks(this, 'tounixtimemilliseconds') / TPMS - 62135596800000n); });
method(JDateTime, 'tostring', function (...a) { return a.length === 0 ? this.$text() : guardFormat('tostring', () => dtFormat(this, formatOf(a, 'tostring'))); });
method(JDateTime, '+', function (...a) {
  if (a.length === 1 && a[0] instanceof JTimeSpan) return addTicks(this, a[0].$t, '+');
  throw err(`datetime에는 timespan만 더할수 있습니다. ('${showArgs(a)}')`);
});
method(JDateTime, '-', function (...a) {
  if (a.length === 0) throw err('datetime에는 단항 연산자 -를 쓸수 없습니다.');
  return subtract(this, a[0], '-');
});
// C#처럼 종류는 비교하지 않고 틱만 비교
method(JDateTime, '==', function (...a) { return a.length > 0 && a[0] instanceof JDateTime && a[0].$t === this.$t; });
method(JDateTime, '<', function (...a) {
  if (a.length > 0 && a[0] instanceof JDateTime) return this.$t < a[0].$t;
  throw err(`datetime은 datetime과만 비교할수 있습니다. ('${showArgs(a)}')`);
});

// ── timespan의 함수와 연산자 ──
function tsChecked(t, name) {
  if (t > TS_MAX || t < TS_MIN) throw rangeErr(name, NET_TS_LONG);
  return t;
}
function negate(t, name) {
  if (t === TS_MIN) throw tooLong(name);
  return -t;
}
// 정수를 곱하면 정확하게, 실수를 곱하면 가장 가까운 틱으로
function multiply(t, f, name) {
  if (f === null || f === undefined) throw nullError();
  const i = tryInt(f);
  if (i !== undefined) {
    const r = t * BigInt(i);
    if (r > TS_MAX || r < TS_MIN) throw rangeErr(name, NET_OVERFLOW);
    return r;
  }
  const x = tryReal(f);
  if (x !== undefined) return ticksOf(Number(t) * x, name);
  throw err(`${name}: timespan에는 숫자만 곱할수 있습니다. ('${show(f)}')`);
}
// 숫자로 나누면 timespan, timespan으로 나누면 몇 배인지 (실수)
function divide(t, v, name) {
  if (v instanceof JTimeSpan) {
    if (v.$t === 0n) throw err(`${name}: 0으로 나눌수 없습니다.`);
    return D(Number(t) / Number(v.$t));
  }
  if (v === null || v === undefined) throw nullError();
  const x = tryReal(v);
  if (x === undefined) throw err(`${name}: timespan은 숫자나 timespan으로만 나눌수 있습니다. ('${show(v)}')`);
  if (x === 0) throw err(`${name}: 0으로 나눌수 없습니다.`);
  return mkTS(ticksOf(Number(t) / x, name));
}
method(JTimeSpan, 'add', function (...a) { return mkTS(tsChecked(this.$t + timespanOf(one(a, 'add'), 'add'), 'add')); });
method(JTimeSpan, 'subtract', function (...a) { return mkTS(tsChecked(this.$t - timespanOf(one(a, 'subtract'), 'subtract'), 'subtract')); });
method(JTimeSpan, 'negate', function () { return mkTS(negate(this.$t, 'negate')); });
method(JTimeSpan, 'duration', function () {
  if (this.$t === TS_MIN) throw err('duration: 시간 간격이 너무 깁니다.');
  return mkTS(this.$t < 0n ? -this.$t : this.$t);
});
method(JTimeSpan, 'multiply', function (...a) { return mkTS(multiply(this.$t, one(a, 'multiply'), 'multiply')); });
method(JTimeSpan, 'divide', function (...a) { return divide(this.$t, one(a, 'divide'), 'divide'); });
method(JTimeSpan, 'tostring', function (...a) { return a.length === 0 ? this.$text() : guardFormat('tostring', () => tsFormat(this.$t, formatOf(a, 'tostring'))); });
method(JTimeSpan, '+', function (...a) { return a.length === 0 ? this : mkTS(tsChecked(this.$t + timespanOf(a[0], '+'), '+')); });
method(JTimeSpan, '-', function (...a) { return mkTS(a.length === 0 ? negate(this.$t, '-') : tsChecked(this.$t - timespanOf(a[0], '-'), '-')); });
method(JTimeSpan, '*', function (...a) { return mkTS(multiply(this.$t, one(a, '*'), '*')); });
method(JTimeSpan, '/', function (...a) { return divide(this.$t, one(a, '/'), '/'); });
method(JTimeSpan, '==', function (...a) { return a.length > 0 && a[0] instanceof JTimeSpan && a[0].$t === this.$t; });
method(JTimeSpan, '<', function (...a) {
  if (a.length > 0 && a[0] instanceof JTimeSpan) return this.$t < a[0].$t;
  throw err(`timespan은 timespan과만 비교할수 있습니다. ('${showArgs(a)}')`);
});

// ── 서식 (C#의 DateTimeFormat, TimeSpanFormat, InvariantCulture) ──
const DAY_NAMES = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
const MONTH_NAMES = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
const DT_STANDARD = {
  d: 'MM/dd/yyyy', D: 'dddd, dd MMMM yyyy', f: 'dddd, dd MMMM yyyy HH:mm', F: 'dddd, dd MMMM yyyy HH:mm:ss', g: 'MM/dd/yyyy HH:mm', G: 'MM/dd/yyyy HH:mm:ss',
  m: 'MMMM dd', M: 'MMMM dd', o: "yyyy'-'MM'-'dd'T'HH':'mm':'ss.fffffffK", O: "yyyy'-'MM'-'dd'T'HH':'mm':'ss.fffffffK",
  r: "ddd, dd MMM yyyy HH':'mm':'ss 'GMT'", R: "ddd, dd MMM yyyy HH':'mm':'ss 'GMT'", s: "yyyy'-'MM'-'dd'T'HH':'mm':'ss",
  t: 'HH:mm', T: 'HH:mm:ss', u: "yyyy'-'MM'-'dd HH':'mm':'ss'Z'", U: 'dddd, dd MMMM yyyy HH:mm:ss', y: 'yyyy MMMM', Y: 'yyyy MMMM',
};
const formatError = () => new NetFormatError(NET_FORMAT);
const repeatOf = (f, i) => { let j = i + 1; while (j < f.length && f[j] === f[i]) j++; return j - i; };
const pad = (v, n) => String(v).padStart(n, '0');
// 따옴표로 감싼 글자 (DateTimeFormat.ParseQuoteString): [글자, 따옴표를 포함한 길이]
function quotedText(f, pos) {
  const q = f[pos];
  let i = pos + 1, s = '';
  while (i < f.length) {
    const c = f[i++];
    if (c === q) return [s, i - pos];
    if (c === '\\') {
      if (i >= f.length) throw formatError();
      s += f[i++];
    } else s += c;
  }
  throw new NetFormatError(`Cannot find a matching quote character for the character '${q}'.`);
}
// 오프셋(밀리초) → '+09:00' 등
function offsetText(ms, len) {
  const sign = ms >= 0 ? '+' : '-';
  const a = Math.abs(ms), h = Math.floor(a / 3600000), m = Math.floor(a / 60000) % 60;
  if (len <= 1) return sign + h;
  return sign + pad(h, 2) + (len >= 3 ? ':' + pad(m, 2) : '');
}
function dtFormat(d, f) {
  if (f.length === 0) f = 'G';
  if (f.length === 1) {
    const pattern = DT_STANDARD[f];
    if (pattern === undefined) throw formatError();
    // 'U': UTC로 바꿔서 (종류가 unspecified라면 local로 봄)
    if (f === 'U' && d.$k !== 1) d = mkDT(toUtcTicks(d), 1);
    f = pattern;
  }
  return dtCustom(d, f);
}
function dtCustom(d, f) {
  const p = d.$parts;
  let out = '', timeOnly = true;
  for (let i = 0; i < f.length;) {
    const c = f[i];
    let n = 1;
    switch (c) {
      case 'g': n = repeatOf(f, i); out += 'A.D.'; break;
      case 'h': n = repeatOf(f, i); out += pad(p.hour % 12 === 0 ? 12 : p.hour % 12, Math.min(n, 2)); break;
      case 'H': n = repeatOf(f, i); out += pad(p.hour, Math.min(n, 2)); break;
      case 'm': n = repeatOf(f, i); out += pad(p.minute, Math.min(n, 2)); break;
      case 's': n = repeatOf(f, i); out += pad(p.second, Math.min(n, 2)); break;
      case 'f': case 'F': {
        n = repeatOf(f, i);
        if (n > 7) throw formatError();
        let x = Math.floor(p.fraction / 10 ** (7 - n)), k = n;
        if (c === 'f') out += pad(x, n);
        else {
          while (k > 0 && x % 10 === 0) { x /= 10; k--; }
          if (k > 0) out += pad(x, k);
          else if (out.endsWith('.')) out = out.slice(0, -1);
        }
        break;
      }
      case 't': n = repeatOf(f, i); out += n === 1 ? (p.hour < 12 ? 'A' : 'P') : (p.hour < 12 ? 'AM' : 'PM'); break;
      case 'd':
        n = repeatOf(f, i);
        out += n <= 2 ? pad(p.day, n) : n === 3 ? DAY_NAMES[p.dayOfWeek].slice(0, 3) : DAY_NAMES[p.dayOfWeek];
        timeOnly = false;
        break;
      case 'M':
        n = repeatOf(f, i);
        out += n <= 2 ? pad(p.month, n) : n === 3 ? MONTH_NAMES[p.month - 1].slice(0, 3) : MONTH_NAMES[p.month - 1];
        timeOnly = false;
        break;
      case 'y': n = repeatOf(f, i); out += n <= 2 ? pad(p.year % 100, n) : pad(p.year, n); timeOnly = false; break;
      case 'z': {
        n = repeatOf(f, i);
        // 시각만 쓰는 형식에 날짜가 없는 값(첫날)이라면 지금의 오프셋
        const ms = timeOnly && d.$t < TPD ? utcOffsetAt(Date.now()) : d.$k === 1 ? 0 : localOffset(d.$t, d.$k);
        out += offsetText(ms, n);
        break;
      }
      case 'K': if (d.$k === 1) out += 'Z'; else if (d.$k >= 2) out += offsetText(localOffset(d.$t, d.$k), 3); break;
      case ':': out += ':'; break;
      case '/': out += '/'; break;
      case "'": case '"': { const [s, len] = quotedText(f, i); out += s; n = len; break; }
      case '%':
        if (i + 1 >= f.length || f[i + 1] === '%') throw formatError();
        out += dtCustom(d, f[i + 1]);
        n = 2;
        break;
      case '\\':
        if (i + 1 >= f.length) throw formatError();
        out += f[i + 1];
        n = 2;
        break;
      default: out += c; break;
    }
    i += n;
  }
  return out;
}
// TimeSpan의 표준 서식: c(t, T), g, G
function tsStandard(t, f) {
  const neg = t < 0n, a = neg ? -t : t;
  const days = a / TPD, rest = Number(a % TPD);
  const h = Math.floor(rest / 36000000000), m = Math.floor(rest / 600000000) % 60, s = Math.floor(rest / 10000000) % 60;
  let fraction = rest % 10000000;
  let digits = f === 'G' ? 7 : fraction === 0 ? 0 : 7;
  if (f === 'g') while (digits > 0 && fraction % 10 === 0) { fraction /= 10; digits--; }
  let out = neg ? '-' : '';
  if (days > 0n || f === 'G') out += days + (f === 'c' ? '.' : ':');
  out += (f === 'g' ? String(h) : pad(h, 2)) + ':' + pad(m, 2) + ':' + pad(s, 2);
  if (digits > 0) out += '.' + pad(fraction, digits);
  return out;
}
function tsFormat(t, f) {
  if (f.length === 0) return tsStandard(t, 'c');
  if (f.length === 1) {
    if (f === 'c' || f === 't' || f === 'T') return tsStandard(t, 'c');
    if (f === 'g' || f === 'G') return tsStandard(t, f);
    throw formatError();
  }
  return tsCustom(t, f);
}
function tsCustom(t, f) {
  const a = t < 0n ? -t : t;
  const day = a / TPD, time = Number(a % TPD);
  const h = Math.floor(time / 36000000000), m = Math.floor(time / 600000000) % 60, s = Math.floor(time / 10000000) % 60, fraction = time % 10000000;
  let out = '';
  for (let i = 0; i < f.length;) {
    const c = f[i];
    let n;
    switch (c) {
      case 'h': case 'm': case 's':
        n = repeatOf(f, i);
        if (n > 2) throw formatError();
        out += pad(c === 'h' ? h : c === 'm' ? m : s, n);
        break;
      case 'f': case 'F': {
        n = repeatOf(f, i);
        if (n > 7) throw formatError();
        let x = Math.floor(fraction / 10 ** (7 - n)), k = n;
        if (c === 'F') while (k > 0 && x % 10 === 0) { x /= 10; k--; }
        if (k > 0) out += pad(x, k);
        break;
      }
      case 'd':
        n = repeatOf(f, i);
        if (n > 8) throw formatError();
        out += String(day).padStart(n, '0');
        break;
      case "'": case '"': { const [q, len] = quotedText(f, i); out += q; n = len; break; }
      case '%':
        if (i + 1 >= f.length || f[i + 1] === '%') throw formatError();
        out += tsCustom(t, f[i + 1]);
        n = 2;
        break;
      case '\\':
        if (i + 1 >= f.length) throw formatError();
        out += f[i + 1];
        n = 2;
        break;
      default: throw formatError();
    }
    i += n;
  }
  return out;
}

// ── 읽기 (C#의 TimeSpanParse, DateTimeParse를 InvariantCulture로 옮김) ──
// 읽지 못하면 NetParseError (C#의 FormatException, OverflowException 메시지), 형식 없는 tryparse는 실패 이유 없이 null
class NetParseError extends Error {}
const isDigitAt = (s, i) => { const c = s.charCodeAt(i); return c >= 48 && c <= 57; };
const isWhite = (ch) => ch !== undefined && WHITESPACE.has(ch.charCodeAt(0));
const LETTER_RE = /^\p{L}$/u;
const isLetter = (ch) => ch !== undefined && LETTER_RE.test(ch);
// C#의 string.Trim (char.IsWhiteSpace)
function trimWhite(s) {
  let a = 0, b = s.length;
  while (a < b && WHITESPACE.has(s.charCodeAt(a))) a++;
  while (b > a && WHITESPACE.has(s.charCodeAt(b - 1))) b--;
  return s.slice(a, b);
}
// C#의 DateTimeParse.TryParseQuoteString: [글자, 따옴표를 포함한 길이] 또는 null
function parseQuote(f, pos) {
  const q = f[pos];
  let i = pos + 1, s = '';
  while (i < f.length) {
    const c = f[i++];
    if (c === q) return [s, i - pos];
    if (c === '\\') {
      if (i >= f.length) return null;
      s += f[i++];
    } else s += c;
  }
  return null;
}
const BAD_QUOTE = (c) => `Cannot find a matching quote character for the character '${c}'.`;
const BAD_SPEC = (f) => `Format specifier '${f}' was invalid.`;

// ── timespan.parse (TimeSpanParse.cs) ──
const TS_BAD = (s) => new NetParseError(`String '${s}' was not recognized as a valid TimeSpan.`);
const TS_OVER = (s) => new NetParseError(`The TimeSpan string '${s}' could not be parsed because at least one of the numeric components is out of range or contains too many digits.`);
// 시간 간격의 구분 글자 (FormatLiterals): [시작, 일-시, 시-분, 분-초, 초-소수, 끝], InvariantCulture의 지역화 형식은 "d':'h':'mm':'ss'.'FFFFFFF"
const TS_INV = [['', '.', ':', ':', '.', ''], ['-', '.', ':', ':', '.', '']];
const TS_LOC = [['', ':', ':', ':', '.', ''], ['-', ':', ':', ':', '.', '']];
const APP_COMPAT = ':.';
// 소수 부분을 틱(7자리)으로 (TimeSpanToken.NormalizeAndValidateFraction), 범위를 넘으면 -1
function tsFraction(num, zeroes) {
  if (num === 0) return 0;
  if (zeroes === 0 && num > 9999999) return -1;
  const total = String(num).length + zeroes;
  if (total === 7) return num;
  if (total < 7) return num * 10 ** (7 - total);
  if (zeroes > 7) return 0;
  const power = 10 ** (total - 7);
  return Math.floor((num + power / 2) / power);
}
// TryTimeToTicks: 숫자 { num, zeroes }들 → 틱 (long으로 넘치면 C#처럼 감김), 범위 밖이면 null
const ZERO_TOKEN = { num: 0, zeroes: 0 };
function tsTicks(positive, d, h, m, s, f) {
  if (d.num > 10675199 || h.num > 23 || m.num > 59 || s.num > 59) return null;
  const fraction = tsFraction(f.num, f.zeroes);
  if (fraction < 0) return null;
  const ms = (BigInt(d.num) * 86400n + BigInt(h.num) * 3600n + BigInt(m.num) * 60n + BigInt(s.num)) * 1000n;
  if (ms > 922337203685477n) return null;
  const t = BigInt.asIntN(64, ms * 10000n + BigInt(fraction));
  return positive && t < 0n ? null : t;
}
// 음수로 (넘치면 오류)
function tsSigned(t, positive, text) {
  if (positive) return t;
  t = BigInt.asIntN(64, -t);
  if (t > 0n) throw TS_OVER(text);
  return t;
}
// TimeSpan.TryParse, ParseExact의 'g', 'G': 숫자와 구분 글자로 나누고 (TimeSpanTokenizer, TimeSpanRawInfo), 개수와 구분 글자로 형태를 정함
// style: 1 InvariantCulture 형식, 2 지역화 형식, 4 일-시-분-초-소수를 모두 써야 함
function tsParseStandard(text, style) {
  const s = trimWhite(text);
  if (s.length === 0) throw TS_BAD(text);
  const lits = [], nums = [];
  let tokens = 0, last = 0; // last: 0 없음, 2 숫자, 3 구분 글자
  const addSep = (sep) => {
    if (lits.length >= 6 || tokens >= 11) throw TS_BAD(text);
    lits.push(sep);
    tokens++;
  };
  const addNum = (num, zeroes) => {
    if (tokens === 0) addSep('');
    if (nums.length >= 5 || tokens >= 11) throw TS_BAD(text);
    nums.push({ num, zeroes });
    tokens++;
  };
  for (let pos = 0; pos < s.length;) {
    if (isDigitAt(s, pos)) {
      let num = s.charCodeAt(pos) - 48, zeroes = 0;
      if (num === 0) {
        zeroes = 1;
        while (++pos < s.length && isDigitAt(s, pos) && s[pos] === '0') zeroes++;
        if (pos >= s.length || !isDigitAt(s, pos)) { addNum(0, zeroes); last = 2; continue; }
        num = s.charCodeAt(pos) - 48;
      }
      while (++pos < s.length && isDigitAt(s, pos)) {
        num = num * 10 + s.charCodeAt(pos) - 48;
        if (num >= 0x10000000) throw TS_OVER(text);
      }
      addNum(num, zeroes);
      last = 2;
    } else {
      const start = pos;
      while (++pos < s.length && !isDigitAt(s, pos));
      addSep(s.slice(start, pos));
      last = 3;
    }
  }
  if (last === 2) addSep('');
  const L = lits, n = nums, sepCount = lits.length;
  const eq = (...want) => want.every((w, i) => L[i] === w);
  // p: [시작, 일-시, 시-분, 분-초, 초-소수, 끝]
  const full = (p) => sepCount === 6 && eq(p[0], p[1], p[2], p[3], p[4], p[5]);
  const fullD = (p) => sepCount === 2 && eq(p[0], p[5]);
  const fullHM = (p) => sepCount === 3 && eq(p[0], p[2], p[5]);
  const fullDHM = (p) => sepCount === 4 && eq(p[0], p[1], p[2], p[5]);
  const fullHMS = (p) => sepCount === 4 && eq(p[0], p[2], p[3], p[5]);
  const fullDHMS = (p) => sepCount === 5 && eq(p[0], p[1], p[2], p[3], p[5]);
  const fullHMSF = (p) => sepCount === 5 && eq(p[0], p[2], p[3], p[4], p[5]);
  const fullAppCompat = (p) => sepCount === 5 && eq(p[0], p[1], p[2], APP_COMPAT, p[5]);
  const partialAppCompat = (p) => sepCount === 4 && eq(p[0], p[2], APP_COMPAT, p[5]);
  // 확인할 형식 (InvariantCulture 형식, 지역화 형식 순서로, 각각 양수, 음수): [구분 글자, 양수인지]
  const patterns = [];
  if (style & 1) patterns.push([TS_INV[0], true], [TS_INV[1], false]);
  if (style & 2) patterns.push([TS_LOC[0], true], [TS_LOC[1], false]);
  const Z = ZERO_TOKEN;
  // 구분 글자만 맞으면 결정하는 형태 (숫자가 범위를 넘으면 넘침 오류)
  const decide = (match, parts) => {
    for (const [p, positive] of patterns) {
      if (!match(p)) continue;
      const t = tsTicks(positive, ...parts);
      if (t === null) throw TS_OVER(text);
      return mkTS(tsSigned(t, positive, text));
    }
    throw TS_BAD(text);
  };
  // 구분 글자가 맞아도 숫자가 범위를 넘으면 다음 형태를 확인 (하나라도 맞았다면 넘침 오류)
  const tryEach = (forms) => {
    let overflow = false;
    for (const [p, positive] of patterns) {
      for (const [match, parts] of forms) {
        if (!match(p)) continue;
        const t = tsTicks(positive, ...parts);
        if (t !== null) return mkTS(tsSigned(t, positive, text));
        overflow = true;
      }
    }
    throw overflow ? TS_OVER(text) : TS_BAD(text);
  };
  const full_only = (style & 4) !== 0;
  switch (nums.length) {
    case 1:
      if (sepCount !== 2 || full_only) throw TS_BAD(text);
      return decide(fullD, [n[0], Z, Z, Z, Z]);
    case 2:
      if (sepCount !== 3 || full_only) throw TS_BAD(text);
      return decide(fullHM, [Z, n[0], n[1], Z, Z]);
    case 3:
      if (sepCount !== 4 || full_only) throw TS_BAD(text);
      return tryEach([[fullHMS, [Z, n[0], n[1], n[2], Z]], [fullDHM, [n[0], n[1], n[2], Z, Z]], [partialAppCompat, [Z, n[0], n[1], Z, n[2]]]]);
    case 4:
      if (sepCount !== 5 || full_only) throw TS_BAD(text);
      return tryEach([[fullHMSF, [Z, n[0], n[1], n[2], n[3]]], [fullDHMS, [n[0], n[1], n[2], n[3], Z]], [fullAppCompat, [n[0], n[1], n[2], Z, n[3]]]]);
    case 5:
      if (sepCount !== 6) throw TS_BAD(text);
      return decide(full, [n[0], n[1], n[2], n[3], n[4]]);
    default: throw TS_BAD(text);
  }
}
// ParseExact의 'c' ('t', 'T'): [-][d.]hh:mm[:ss[.fffffff]] (TimeSpanParse.StringParser)
function tsParseConstant(text) {
  const s = text;
  let pos = -1, ch = '\0';
  const next = () => { if (pos < s.length) pos++; ch = pos < s.length ? s[pos] : '\0'; };
  const digit = () => ch >= '0' && ch <= '9';
  const parseInt32 = (max) => {
    let i = 0;
    const p = pos;
    while (digit()) {
      if (i >= 0x10000000) throw TS_OVER(text);
      i = (i * 10 + (ch.charCodeAt(0) - 48)) | 0;
      if (i < 0) throw TS_OVER(text);
      next();
    }
    if (p === pos) throw TS_BAD(text);
    if (i > max) throw TS_OVER(text);
    return i;
  };
  const parseTime = () => {
    let time = BigInt(parseInt32(23)) * TPH;
    if (ch !== ':') throw TS_BAD(text);
    next();
    time += BigInt(parseInt32(59)) * TPM;
    if (ch === ':') {
      next();
      if (ch !== '.') time += BigInt(parseInt32(59)) * TPS;
      if (ch === '.') {
        next();
        let f = 10000000;
        while (f > 1 && digit()) {
          f /= 10;
          time += BigInt((ch.charCodeAt(0) - 48) * f);
          next();
        }
      }
    }
    return time;
  };
  const skipBlanks = () => { while (ch === ' ' || ch === '\t') next(); };
  next();
  skipBlanks();
  let negative = false;
  if (ch === '-') { negative = true; next(); }
  let time;
  let k = pos;
  while (k < s.length && isDigitAt(s, k)) k++;
  if (k < s.length && s[k] === ':') time = parseTime();
  else {
    time = BigInt(parseInt32(10675199)) * TPD;
    if (ch === '.') { next(); time += parseTime(); }
  }
  time = BigInt.asIntN(64, time);
  if (negative) {
    time = BigInt.asIntN(64, -time);
    if (time > 0n) throw TS_OVER(text);
  } else if (time < 0n) throw TS_OVER(text);
  skipBlanks();
  if (pos < s.length) throw TS_BAD(text);
  return mkTS(time);
}
// ParseExact의 사용자 지정 형식 (TimeSpanParse.TryParseByFormat): 형식 글자마다 정해진 자리수의 숫자
function tsParseByFormat(text, f) {
  const s = text;
  let pos = -1; // TimeSpanTokenizer(input, -1)
  const nextChar = () => { const p = ++pos; return p >= 0 && p < s.length ? s[p] : '\0'; };
  const backOne = () => { if (pos > 0) pos--; };
  // ParseExactDigits: [성공, 값, 앞의 0 개수]
  const digits = (min, max) => {
    let value = 0, zeroes = 0, len = 0;
    while (len < max) {
      const c = nextChar();
      if (!(c >= '0' && c <= '9')) { backOne(); break; }
      value = value * 10 + (c.charCodeAt(0) - 48);
      if (value === 0) zeroes++;
      len++;
    }
    return [len >= min, value, zeroes];
  };
  const invalid = () => new NetParseError(NET_FORMAT);
  let dd = 0, hh = 0, mm = 0, ss = 0, ff = 0, leadingZeroes = 0;
  const seen = {};
  for (let i = 0; i < f.length;) {
    const c = f[i];
    let len;
    switch (c) {
      case 'h': case 'm': case 's': {
        len = repeatOf(f, i);
        if (len > 2 || seen[c]) throw invalid();
        const [ok, v] = digits(len, len === 1 ? 2 : len);
        if (!ok) throw invalid();
        if (c === 'h') hh = v; else if (c === 'm') mm = v; else ss = v;
        seen[c] = true;
        break;
      }
      case 'f': case 'F': {
        len = repeatOf(f, i);
        if (len > 7 || seen.f) throw invalid();
        const [ok, v, z] = digits(len, len);
        if (!ok && c === 'f') throw invalid();
        ff = v;
        leadingZeroes = z;
        seen.f = true;
        break;
      }
      case 'd': {
        len = repeatOf(f, i);
        if (len > 8 || seen.d) throw invalid();
        const [ok, v] = digits(len < 2 ? 1 : len, len < 2 ? 8 : len);
        if (!ok) throw invalid();
        dd = v;
        seen.d = true;
        break;
      }
      case "'": case '"': {
        const q = parseQuote(f, i);
        if (q === null) throw new NetParseError(BAD_QUOTE(c));
        for (let k = 0; k < q[0].length; k++) if (q[0][k] !== nextChar()) throw invalid();
        len = q[1];
        break;
      }
      case '%':
        if (i + 1 >= f.length || f[i + 1] === '%') throw invalid();
        len = 1;
        break;
      case '\\':
        if (i + 1 >= f.length || nextChar() !== f[i + 1]) throw invalid();
        len = 2;
        break;
      default: throw invalid();
    }
    i += len;
  }
  if (pos < s.length - 1) throw TS_BAD(text);
  const t = tsTicks(true, { num: dd }, { num: hh }, { num: mm }, { num: ss }, { num: ff, zeroes: leadingZeroes });
  if (t === null) throw TS_OVER(text);
  return mkTS(t);
}
// TimeSpan.ParseExact (InvariantCulture)
function tsParseExact(text, f) {
  if (f.length === 0) throw new NetParseError(BAD_SPEC(''));
  if (f.length === 1) {
    switch (f) {
      case 'c': case 't': case 'T': return tsParseConstant(text);
      case 'g': return tsParseStandard(text, 2);
      case 'G': return tsParseStandard(text, 2 | 4);
      default: throw new NetParseError(BAD_SPEC(f));
    }
  }
  return tsParseByFormat(text, f);
}

// ── datetime.parse (DateTimeParse.cs, DateTimeFormatInfo.Tokenize) ──
// 실패 종류 → .NET 메시지 (DateTimeParse.GetDateTimeParseException)
class DtFail { constructor(kind, arg) { this.kind = kind; this.arg = arg; } }
function dtFailMessage(f, s) {
  switch (f.kind) {
    case 'calendar': return `The DateTime represented by the string '${s}' is not supported in calendar 'System.Globalization.GregorianCalendar'.`;
    case 'dayofweek': return `String '${s}' was not recognized as a valid DateTime because the day of week was incorrect.`;
    case 'spec': return BAD_SPEC(f.arg);
    case 'quote': return BAD_QUOTE(f.arg);
    case 'range': return `The DateTime represented by the string '${s}' is out of range.`;
    case 'offset': return `The time zone offset of string '${s}' must be within plus or minus 14 hours.`;
    case 'repeat': return `DateTime pattern '${f.arg}' appears more than once with different values.`;
    case 'format': return NET_FORMAT;
    default: return `String '${s}' was not recognized as a valid DateTime.`;
  }
}
const BAD = () => new DtFail('bad');
// 토큰 종류 (TokenType): 일반 토큰은 0x00ff, 구분 토큰은 0xff00
const T_NUM = 1, T_YEARNUM = 2, T_AM = 3, T_PM = 4, T_MONTH = 5, T_END = 6, T_DOW = 7, T_TZ = 8, T_ERA = 9, T_UNKNOWN = 11, T_IGNORE = 15;
const S_UNK = 0x100, S_END = 0x200, S_SPACE = 0x300, S_AM = 0x400, S_PM = 0x500, S_DATE = 0x600, S_TIME = 0x700, S_YEARSUFF = 0x800, S_MONTHSUFF = 0x900,
  S_DAYSUFF = 0xa00, S_HOURSUFF = 0xb00, S_MINUTESUFF = 0xc00, S_SECONDSUFF = 0xd00, S_LOCALTIME = 0xe00, S_DATEOROFFSET = 0xf00;
const REGULAR_MASK = 0xff, SEPARATOR_MASK = 0xff00;
// InvariantCulture의 토큰 (DateTimeFormatInfo.CreateTokenHashTable): [글자, 종류, 값]
// 글자로 시작하는 토큰은 다음 글자가 글자가 아니어야 하므로 한 자리에서 맞는 토큰은 많아야 하나
const DT_TOKENS = [
  [',', T_IGNORE, 0], ['.', T_IGNORE, 0], [':', S_TIME, 0], ['AM', S_AM | T_AM, 0], ['PM', S_PM | T_PM, 1],
  ['年', S_YEARSUFF, 0], ['년', S_YEARSUFF, 0], ['月', S_MONTHSUFF, 0], ['월', S_MONTHSUFF, 0], ['日', S_DAYSUFF, 0], ['일', S_DAYSUFF, 0],
  ['時', S_HOURSUFF, 0], ['时', S_HOURSUFF, 0], ['分', S_MINUTESUFF, 0], ['秒', S_SECONDSUFF, 0],
  ['-', S_DATEOROFFSET, 0], ['/', S_DATE, 0],
  ...MONTH_NAMES.flatMap((m, i) => [[m, T_MONTH, i + 1], [m.slice(0, 3), T_MONTH, i + 1]]),
  ...DAY_NAMES.flatMap((d, i) => [[d, T_DOW, i], [d.slice(0, 3), T_DOW, i]]),
  ['A.D.', T_ERA, 1], ['AD', T_ERA, 1], ['T', S_LOCALTIME, 0], ['GMT', T_TZ, 0], ['Z', T_TZ, 0],
].filter((t, i, all) => all.findIndex((u) => u[0] === t[0]) === i).map(([s, type, value]) => ({ s, lower: s.toLowerCase(), type, value }));
const lowerOf = (s) => invariantCase(s, false);
// 한 글자씩 읽는 문자열 (C#의 __DTString): v 문자열, i 위치, c 현재 글자 (C#처럼 끝을 넘으면 바꾸지 않음)
class DTString {
  constructor(v) { this.v = v; this.i = -1; this.c = '\0'; }
  get len() { return this.v.length; }
  next() { this.i++; if (this.i < this.v.length) { this.c = this.v[this.i]; return true; } return false; }
  atEnd() { return this.i >= this.v.length; }
  advance(n) { this.i += n; if (this.i < this.v.length) { this.c = this.v[this.i]; return true; } return false; }
  // DateTimeFormatInfo.Tokenize: [종류, 값] 또는 null
  tokenize(mask) {
    const ch = this.c, letter = isLetter(ch), remaining = this.v.length - this.i;
    for (const t of DT_TOKENS) {
      if ((t.type & mask) === 0 || t.s.length > remaining) continue;
      if (letter) {
        const nextIndex = this.i + t.s.length;
        if (nextIndex < this.v.length && isLetter(this.v[nextIndex])) continue;
      }
      if (lowerOf(this.v.substr(this.i, t.s.length)) !== t.lower) continue;
      this.advance(t.s.length);
      return [t.type & mask, t.value];
    }
    return null;
  }
  // GetRegularToken: [종류, 값]
  regularToken() {
    if (this.i >= this.v.length) return [T_END, 0];
    for (;;) {
      if (this.c >= '0' && this.c <= '9') {
        let value = this.c.charCodeAt(0) - 48;
        const start = this.i;
        while (++this.i < this.v.length) {
          this.c = this.v[this.i];
          const d = this.c.charCodeAt(0) - 48;
          if (d >= 0 && d <= 9) value = (value * 10 + d) | 0;
          else break;
        }
        if (this.i - start > 8) return [T_NUM, -1];
        return [this.i - start < 3 ? T_NUM : T_YEARNUM, value];
      }
      if (isWhite(this.c)) {
        let found = false;
        while (++this.i < this.v.length) {
          this.c = this.v[this.i];
          if (!isWhite(this.c)) { found = true; break; }
        }
        if (found) continue;
        return [T_END, 0];
      }
      return this.tokenize(REGULAR_MASK) ?? [T_UNKNOWN, 0];
    }
  }
  // GetSeparatorToken: [종류, 앞의 위치, 앞의 글자]
  separatorToken() {
    const ib = this.i, cb = this.c;
    if (!this.skipWhiteAndRtl()) return [S_END, ib, cb];
    if (!(this.c >= '0' && this.c <= '9')) {
      const t = this.tokenize(SEPARATOR_MASK);
      return [t ? t[0] : S_SPACE, ib, cb];
    }
    return [S_SPACE, ib, cb];
  }
  skipWhiteAndRtl() {
    if (this.i >= this.v.length) return false;
    if (!isWhite(this.c) && this.c !== '‏') return true;
    while (++this.i < this.v.length) {
      this.c = this.v[this.i];
      if (!isWhite(this.c) && this.c !== '‏') return true;
    }
    return false;
  }
  // 대소문자 구분 없이 지금 위치부터 같은지 (위치는 그대로)
  matchWordAt(target) { return this.i + target.length <= this.v.length && lowerOf(this.v.substr(this.i, target.length)) === lowerOf(target); }
  // Match(string): 다음 위치부터 같으면 그 끝으로 (다르면 위치가 하나 앞으로 간 채로 남음)
  matchText(s) {
    if (++this.i < this.v.length && this.v.startsWith(s, this.i)) { this.i += s.length - 1; return true; }
    return false;
  }
  // Match(char): 다음 글자가 같으면 (' '는 U+00A0, U+202F도)
  matchChar(ch) {
    if (++this.i >= this.v.length) return false;
    const x = this.v[this.i];
    if (x === ch || (ch === ' ' && (x === ' ' || x === ' '))) { this.c = ch; return true; }
    this.i--;
    return false;
  }
  repeatCount() {
    const r = this.v[this.i];
    let pos = this.i + 1;
    while (pos < this.v.length && this.v[pos] === r) pos++;
    const n = pos - this.i;
    this.i = pos - 1;
    return n;
  }
  nextDigit() { return ++this.i < this.v.length && isDigitAt(this.v, this.i); }
  char() { return this.v[this.i]; }
  digit() { return this.v.charCodeAt(this.i) - 48; }
  skipWhite() { while (this.i + 1 < this.v.length && isWhite(this.v[this.i + 1])) this.i++; }
  // GetSubString: { index, length, type: 'num' | 'other' | 'invalid' | 'end', value }
  subString() {
    const sub = { index: this.i, length: 0, type: 'unknown', value: 0 };
    while (this.i + sub.length < this.v.length) {
      const num = isDigitAt(this.v, this.i + sub.length);
      const type = num ? 'num' : 'other';
      if (sub.length === 0) sub.type = type;
      else if (sub.type !== type) break;
      sub.length++;
      if (!num) break;
      if (sub.length > 8) { sub.type = 'invalid'; return sub; }
      sub.value = sub.value * 10 + this.v.charCodeAt(this.i + sub.length - 1) - 48;
    }
    if (sub.length === 0) sub.type = 'end';
    return sub;
  }
  consume(sub) { this.i = sub.index + sub.length; if (this.i < this.v.length) this.c = this.v[this.i]; }
}
// ParseDigits: 숫자 min ~ max자리 (digitLen 하나라면 1은 1~2자리, 나머지는 그 자리수), 실패하면 null (위치는 그대로)
function parseDigits(str, min, max = min === 1 ? 2 : min) {
  let value = 0, n = 0;
  const start = str.i;
  while (n < max) {
    if (!str.nextDigit()) { str.i--; break; }
    value = (value * 10 + str.digit()) | 0;
    n++;
  }
  if (n < min) { str.i = start; return null; }
  return value;
}
// ParseFraction (형식 없는 읽기): 소수점 다음 숫자들 → [숫자가 있었는지, 값]
function parseFraction(str) {
  let result = 0, base = 0.1, digits = 0;
  while (str.next() && str.c >= '0' && str.c <= '9') {
    result += (str.c.charCodeAt(0) - 48) * base;
    base *= 0.1;
    digits++;
  }
  return [digits > 0, result];
}
// ParseTimeZone (형식 없는 읽기): +9, +09, +0900, +09:00 → 틱, 아니면 null
function parseTimeZone(str) {
  let sub = str.subString();
  if (sub.length !== 1) return null;
  const sign = str.v[sub.index];
  if (sign !== '+' && sign !== '-') return null;
  str.consume(sub);
  sub = str.subString();
  if (sub.type !== 'num') return null;
  let hour, minute = 0;
  if (sub.length === 1 || sub.length === 2) {
    hour = sub.value;
    str.consume(sub);
    sub = str.subString();
    if (sub.length === 1 && str.v[sub.index] === ':') {
      str.consume(sub);
      sub = str.subString();
      if (sub.type !== 'num' || sub.length < 1 || sub.length > 2) return null;
      minute = sub.value;
      str.consume(sub);
    }
  } else if (sub.length === 3 || sub.length === 4) {
    hour = Math.floor(sub.value / 100);
    minute = sub.value % 100;
    str.consume(sub);
  } else return null;
  if (minute >= 60) return null;
  const t = BigInt(hour * 3600 + minute * 60) * TPS;
  return sign === '-' ? -t : t;
}
// MatchWord: 대소문자 구분 없이 같고 다음 글자가 글자가 아니면 그 다음으로
function matchWord(str, target) {
  if (target.length > str.v.length - str.i) return false;
  if (lowerOf(str.v.substr(str.i, target.length)) !== lowerOf(target)) return false;
  const next = str.i + target.length;
  if (next < str.v.length && isLetter(str.v[next])) return false;
  str.i = next;
  if (str.i < str.v.length) str.c = str.v[str.i];
  return true;
}
// 읽은 결과 (DateTimeResult)
const F_YEAR = 1, F_MONTH = 2, F_DAY = 4, F_HOUR = 8, F_MINUTE = 0x10, F_SECOND = 0x20, F_TIME = 0x40, F_DATE = 0x80, F_TZ = 0x100, F_TZUTC = 0x200;
const newResult = () => ({ year: -1, month: -1, day: -1, hour: -1, minute: -1, second: -1, fraction: -1, era: -1, flags: 0, offset: 0n });
// 두 자리 연도 (GregorianCalendar.ToFourDigitYear, TwoDigitYearMax 2049)
const fourDigitYear = (y) => (y < 100 ? (y > 49 ? 1900 : 2000) + y : y);
// 연월일시분초 → 틱 (GregorianCalendar.TryToDateTime), 아니면 null
function toTicks(r) {
  if (r.era !== 0 && r.era !== 1) return null;
  const d = dateTicks(r.year, r.month, r.day), t = timeTicks(r.hour, r.minute, r.second);
  return d === null || t === null ? null : d + t;
}
const validDay = (y, m, d) => dateTicks(y, m, d) !== null;
// 지금의 지역 시각 (DateTime.Now)
const localNow = () => toLocal(nowTicks());
// 빠진 날짜는 지금 날짜/첫날로, 빠진 시각은 0으로 (CheckDefaultDateTime)
function defaultDateTime(r) {
  if (r.year === -1 || r.month === -1 || r.day === -1) {
    const now = localNow().$parts;
    if (r.month === -1 && r.day === -1) {
      if (r.year === -1) { r.year = now.year; r.month = now.month; r.day = now.day; } else { r.month = 1; r.day = 1; }
    } else {
      if (r.year === -1) r.year = now.year;
      if (r.month === -1) r.month = 1;
      if (r.day === -1) r.day = 1;
    }
  }
  if (r.hour === -1) r.hour = 0;
  if (r.minute === -1) r.minute = 0;
  if (r.second === -1) r.second = 0;
  if (r.era === -1) r.era = 0;
}
// 시간대가 있다면 지역 시각으로, 'Z'나 GMT라면 utc로 (DetermineTimeZoneAdjustments, DateTimeStyles.RoundtripKind): [틱, 종류]
const MAX_OFFSET = 14n * TPH;
function zoneAdjust(r, t, timeOnly) {
  if (r.offset < -MAX_OFFSET || r.offset > MAX_OFFSET) throw new DtFail('offset');
  if ((r.flags & F_TZ) === 0) return mkDT(t, 0);
  if ((r.flags & F_TZUTC) !== 0) return mkDT(t, 1);
  // AdjustTimeZoneToLocal
  let k = 2;
  if (t < TPD) {
    t = t - r.offset + BigInt(timeOnly ? utcOffsetAt(Date.now()) : localOffset(t, 2)) * TPMS;
    if (t < 0n) t += TPD;
  } else {
    const u = t - r.offset;
    if (u < 0n || u > DT_MAX) t = u + BigInt(localOffset(t, 2)) * TPMS;
    else [t, k] = localFromUtc(u);
  }
  if (t < 0n || t > DT_MAX) throw new DtFail('range');
  return mkDT(t, k);
}
// 소수 초와 24시(다음날 0시)를 더함
function addFraction(t, fraction, endOfDay) {
  if (fraction > 0) {
    t += BigInt(roundEven(fraction * 10000000));
    if (t > DT_MAX) throw BAD();
  }
  if (endOfDay) {
    t += TPD;
    if (t > DT_MAX) throw BAD();
  }
  return t;
}

// 형식 없는 읽기 (DateTimeParse.TryParse, Lex): 숫자와 단어를 토큰으로 나눠서 상태표(DateParsingStates)로 날짜/시각의 형태를 정함
// 토큰 형태 (DTT)
const D_END = 0, D_NUMEND = 1, D_NUMAMPM = 2, D_NUMSPACE = 3, D_NUMDATESEP = 4, D_NUMTIMESEP = 5, D_MONTHEND = 6, D_MONTHSPACE = 7, D_MONTHDATESEP = 8,
  D_NUMDATESUFF = 9, D_NUMTIMESUFF = 10, D_DAYOFWEEK = 11, D_YEARSPACE = 12, D_YEARDATESEP = 13, D_YEAREND = 14, D_TIMEZONE = 15, D_ERA = 16, D_UNK = 18, D_NUMLOCALTIME = 19;
// 상태 (DS)
const BEGIN = 0, N = 1, NN = 2, D_Nd = 3, D_NN = 4, D_NNd = 5, D_M = 6, D_MN = 7, D_NM = 8, D_MNd = 9, D_NDS = 10, D_Y = 11, D_YN = 12, D_YNd = 13, D_YM = 14,
  D_YMd = 15, D_S = 16, T_S = 17, T_Nt = 18, T_NNt = 19, ERROR = 20, DX_NN = 21, DX_NNN = 22, DX_MN = 23, DX_NM = 24, DX_MNN = 25, DX_DS = 26, DX_DSN = 27,
  DX_NDS = 28, DX_NNDS = 29, DX_YNN = 30, DX_YMN = 31, DX_YN = 32, DX_YM = 33, TX_N = 34, TX_NN = 35, TX_NNN = 36, TX_TS = 37, DX_NNY = 38;
// 상태 × 토큰 형태 (18개) → 다음 상태
const STATES = [
  BEGIN, ERROR, TX_N, N, D_Nd, T_Nt, ERROR, D_M, D_M, D_S, T_S, BEGIN, D_Y, D_Y, ERROR, BEGIN, BEGIN, ERROR,
  ERROR, DX_NN, TX_NN, NN, D_NNd, ERROR, DX_NM, D_NM, D_MNd, D_NDS, ERROR, N, D_YN, D_YNd, DX_YN, N, N, ERROR,
  DX_NN, DX_NNN, TX_NNN, DX_NNN, ERROR, T_Nt, DX_MNN, DX_MNN, ERROR, ERROR, T_S, NN, DX_NNY, ERROR, DX_NNY, NN, NN, ERROR,
  ERROR, DX_NN, ERROR, D_NN, D_NNd, ERROR, DX_NM, D_MN, D_MNd, ERROR, ERROR, D_Nd, D_YN, D_YNd, DX_YN, ERROR, D_Nd, ERROR,
  DX_NN, DX_NNN, TX_N, DX_NNN, ERROR, T_Nt, DX_MNN, DX_MNN, ERROR, DX_DS, T_S, D_NN, DX_NNY, ERROR, DX_NNY, ERROR, D_NN, ERROR,
  ERROR, DX_NNN, DX_NNN, DX_NNN, ERROR, ERROR, DX_MNN, DX_MNN, ERROR, DX_DS, ERROR, D_NNd, DX_NNY, ERROR, DX_NNY, ERROR, D_NNd, ERROR,
  ERROR, DX_MN, ERROR, D_MN, D_MNd, ERROR, ERROR, ERROR, ERROR, ERROR, ERROR, D_M, D_YM, D_YMd, DX_YM, ERROR, D_M, ERROR,
  DX_MN, DX_MNN, DX_MNN, DX_MNN, ERROR, T_Nt, ERROR, ERROR, ERROR, DX_DS, T_S, D_MN, DX_YMN, ERROR, DX_YMN, ERROR, D_MN, ERROR,
  DX_NM, DX_MNN, DX_MNN, DX_MNN, ERROR, T_Nt, ERROR, ERROR, ERROR, DX_DS, T_S, D_NM, DX_YMN, ERROR, DX_YMN, ERROR, D_NM, ERROR,
  ERROR, DX_MNN, ERROR, DX_MNN, ERROR, ERROR, ERROR, ERROR, ERROR, ERROR, ERROR, D_MNd, DX_YMN, ERROR, DX_YMN, ERROR, D_MNd, ERROR,
  DX_NDS, DX_NNDS, DX_NNDS, DX_NNDS, ERROR, T_Nt, ERROR, ERROR, ERROR, D_NDS, T_S, D_NDS, ERROR, ERROR, ERROR, ERROR, D_NDS, ERROR,
  ERROR, DX_YN, ERROR, D_YN, D_YNd, ERROR, DX_YM, D_YM, D_YMd, D_YM, ERROR, D_Y, ERROR, ERROR, ERROR, ERROR, D_Y, ERROR,
  DX_YN, DX_YNN, DX_YNN, DX_YNN, ERROR, ERROR, DX_YMN, DX_YMN, ERROR, ERROR, ERROR, D_YN, ERROR, ERROR, ERROR, ERROR, D_YN, ERROR,
  ERROR, DX_YNN, DX_YNN, DX_YNN, ERROR, ERROR, DX_YMN, DX_YMN, ERROR, ERROR, ERROR, D_YN, ERROR, ERROR, ERROR, ERROR, D_YN, ERROR,
  DX_YM, DX_YMN, DX_YMN, DX_YMN, ERROR, ERROR, ERROR, ERROR, ERROR, ERROR, ERROR, D_YM, ERROR, ERROR, ERROR, ERROR, D_YM, ERROR,
  ERROR, DX_YMN, DX_YMN, DX_YMN, ERROR, ERROR, ERROR, ERROR, ERROR, ERROR, ERROR, D_YM, ERROR, ERROR, ERROR, ERROR, D_YM, ERROR,
  DX_DS, DX_DSN, TX_N, T_Nt, ERROR, T_Nt, ERROR, ERROR, ERROR, D_S, T_S, D_S, ERROR, ERROR, ERROR, ERROR, D_S, ERROR,
  TX_TS, TX_TS, TX_TS, T_Nt, D_Nd, ERROR, ERROR, ERROR, ERROR, D_S, T_S, T_S, ERROR, ERROR, ERROR, T_S, T_S, ERROR,
  ERROR, TX_NN, TX_NN, TX_NN, ERROR, T_NNt, DX_NM, D_NM, ERROR, ERROR, T_S, ERROR, ERROR, ERROR, ERROR, T_Nt, T_Nt, TX_NN,
  ERROR, TX_NNN, TX_NNN, TX_NNN, ERROR, ERROR, ERROR, ERROR, ERROR, ERROR, T_S, T_NNt, ERROR, ERROR, ERROR, T_NNt, T_NNt, TX_NNN,
];
const nextState = (dps, dtt) => STATES[dps * 18 + dtt];
// 시각 다음의 시간대 (HandleTimeZone): 공백 다음에 +, -가 있으면 읽음
function handleTimeZone(str, r) {
  if (str.i < str.len - 1) {
    let ch = str.v[str.i], ws = 0;
    while (isWhite(ch) && str.i + ws < str.len - 1) { ws++; ch = str.v[str.i + ws]; }
    if (ch === '+' || ch === '-') {
      str.i += ws;
      if ((r.flags & F_TZ) !== 0) return false;
      r.flags |= F_TZ;
      const o = parseTimeZone(str);
      if (o === null) return false;
      r.offset = o;
    }
  }
  return true;
}
// '#2026-12-25#'처럼 #으로 감싸거나 끝에 '\0'만 있는 경우 (VerifyValidPunctuation)
function validPunctuation(str) {
  let ch = str.v[str.i];
  if (ch === '#') {
    let start = false, end = false;
    for (let i = 0; i < str.len; i++) {
      ch = str.v[i];
      if (ch === '#') {
        if (start) { if (end) return false; end = true; } else start = true;
      } else if (ch === '\0') {
        if (!end) return false;
      } else if (!isWhite(ch)) {
        if (!start || end) return false;
      }
    }
    if (!end) return false;
    str.next();
    return true;
  }
  if (ch === '\0') {
    for (let i = str.i + 1; i < str.len; i++) if (str.v[i] !== '\0') return false;
    str.i = str.len;
    return true;
  }
  return false;
}
// 토큰 하나 (DateTimeParse.Lex): 실패하면 false
function lex(dps, str, dtok, raw, r) {
  dtok.dtt = D_UNK;
  const [type, value] = str.regularToken();
  // '-'를 날짜 구분 글자로 볼지 (아니면 공백, 시간대의 시작)
  const dateOrOffset = (sepDtt, spaceDtt, ib, cb) => {
    if (nextState(dps, sepDtt) === ERROR && nextState(dps, spaceDtt) > ERROR) {
      str.i = ib;
      str.c = cb;
      return spaceDtt;
    }
    return sepDtt;
  };
  switch (type) {
    case T_NUM: case T_YEARNUM: {
      if (raw.count === 3 || value === -1) return false;
      if (dps === T_NNt && str.i < str.len - 1) {
        const ch = str.v[str.i];
        if (ch === '.' || ch === ',') raw.fraction = parseFraction(str)[1];
      }
      if ((dps === T_NNt || dps === T_Nt) && str.i < str.len - 1 && !handleTimeZone(str, r)) return false;
      dtok.num = value;
      if (type === T_YEARNUM) {
        if (raw.year !== -1) return false;
        raw.year = value;
        const [sep, ib, cb] = str.separatorToken();
        switch (sep) {
          case S_END: dtok.dtt = D_YEAREND; break;
          case S_AM: case S_PM:
            if (raw.timeMark === -1) { raw.timeMark = sep === S_AM ? 0 : 1; dtok.dtt = D_YEARSPACE; }
            break;
          case S_SPACE: dtok.dtt = D_YEARSPACE; break;
          case S_DATE: dtok.dtt = D_YEARDATESEP; break;
          case S_TIME: return false;
          case S_DATEOROFFSET: dtok.dtt = dateOrOffset(D_YEARDATESEP, D_YEARSPACE, ib, cb); break;
          case S_YEARSUFF: case S_MONTHSUFF: case S_DAYSUFF: dtok.dtt = D_NUMDATESUFF; dtok.suffix = sep; break;
          case S_HOURSUFF: case S_MINUTESUFF: case S_SECONDSUFF: dtok.dtt = D_NUMTIMESUFF; dtok.suffix = sep; break;
          default: return false;
        }
        return true;
      }
      const [sep, ib, cb] = str.separatorToken();
      switch (sep) {
        case S_END: dtok.dtt = D_NUMEND; addNumber(raw, value); break;
        case S_AM: case S_PM:
          if (raw.timeMark === -1) {
            raw.timeMark = sep === S_AM ? 0 : 1;
            dtok.dtt = D_NUMAMPM;
            if (dps === D_NN && !terminalState(DX_NN, r, raw)) return false;
            addNumber(raw, value);
          } else break;
          if ((dps === T_NNt || dps === T_Nt) && !handleTimeZone(str, r)) return false;
          break;
        case S_SPACE: dtok.dtt = D_NUMSPACE; addNumber(raw, value); break;
        case S_DATE: dtok.dtt = D_NUMDATESEP; addNumber(raw, value); break;
        case S_DATEOROFFSET: dtok.dtt = dateOrOffset(D_NUMDATESEP, D_NUMSPACE, ib, cb); addNumber(raw, value); break;
        case S_TIME: dtok.dtt = D_NUMTIMESEP; addNumber(raw, value); break;
        case S_YEARSUFF: dtok.num = fourDigitYear(value); dtok.dtt = D_NUMDATESUFF; dtok.suffix = sep; break;
        case S_MONTHSUFF: case S_DAYSUFF: dtok.dtt = D_NUMDATESUFF; dtok.suffix = sep; break;
        case S_HOURSUFF: case S_MINUTESUFF: case S_SECONDSUFF: dtok.dtt = D_NUMTIMESUFF; dtok.suffix = sep; break;
        case S_LOCALTIME: dtok.dtt = D_NUMLOCALTIME; addNumber(raw, value); break;
        default: return false;
      }
      break;
    }
    case T_DOW:
      if (raw.dayOfWeek !== -1) return false;
      raw.dayOfWeek = value;
      dtok.dtt = D_DAYOFWEEK;
      break;
    case T_MONTH: {
      if (raw.month !== -1) return false;
      const [sep, ib, cb] = str.separatorToken();
      switch (sep) {
        case S_END: dtok.dtt = D_MONTHEND; break;
        case S_SPACE: dtok.dtt = D_MONTHSPACE; break;
        case S_DATE: dtok.dtt = D_MONTHDATESEP; break;
        case S_DATEOROFFSET: dtok.dtt = dateOrOffset(D_MONTHDATESEP, D_MONTHSPACE, ib, cb); break;
        default: return false;
      }
      raw.month = value;
      break;
    }
    case T_ERA:
      r.era = value;
      dtok.dtt = D_ERA;
      break;
    case T_TZ:
      if ((r.flags & F_TZ) !== 0) return false;
      dtok.dtt = D_TIMEZONE;
      r.flags |= F_TZ | F_TZUTC;
      r.offset = 0n;
      break;
    case T_END: dtok.dtt = D_END; break;
    case T_IGNORE: break;
    case T_AM: case T_PM:
      if (raw.timeMark !== -1) return false;
      raw.timeMark = value;
      break;
    case T_UNKNOWN: {
      if (isLetter(str.c)) return false;
      if ((str.c === '-' || str.c === '+') && (r.flags & F_TZ) === 0) {
        const at = str.i;
        const o = parseTimeZone(str);
        if (o !== null) { r.offset = o; r.flags |= F_TZ; return true; }
        str.i = at;
      }
      return validPunctuation(str);
    }
  }
  return true;
}
// 숫자 (DateTimeRawInfo: 3칸, 개수만 0으로 되돌림)
function addNumber(raw, v) { raw.num[raw.count++] = v; }
// 날짜 형태 → 연월일 (GetDayOf..., InvariantCulture의 순서: 월/일/연, 월 일, 연 월)
function setDate(r, y, m, d) {
  if (!validDay(y, m, d)) return false;
  r.year = y; r.month = m; r.day = d;
  return true;
}
function haveDate(r, y, m, d) {
  if (!setDate(r, y, m, d)) return false;
  r.flags |= F_DATE;
  return true;
}
const defaultYear = (r) => { r.year = localNow().$parts.year; };
function terminalState(dps, r, raw) {
  const n = raw.num;
  const date = (f) => (r.flags & F_DATE) === 0 && f();
  const time = (f) => (r.flags & F_TIME) === 0 && f();
  let ok = true;
  switch (dps) {
    case DX_NN: ok = date(() => { defaultYear(r); return haveDate(r, r.year, n[0], n[1]); }); break;
    case DX_NNN: ok = date(() => haveDate(r, fourDigitYear(n[2]), n[0], n[1])); break;
    // 월 숫자: 올해의 그 날 (HaveDate 표시는 하지 않음)
    case DX_MN: ok = date(() => { defaultYear(r); return setDate(r, r.year, raw.month, n[0]); }); break;
    // 숫자 월: 월 일 순서이고 연 월 순서이므로 숫자를 연도로 봄 (그 달의 1일, HaveDate 표시는 하지 않음)
    case DX_NM: ok = date(() => setDate(r, fourDigitYear(n[0]), raw.month, 1)); break;
    case DX_MNN: ok = date(() => haveDate(r, fourDigitYear(n[1]), raw.month, n[0]) || haveDate(r, fourDigitYear(n[0]), raw.month, n[1])); break;
    case DX_YNN: case DX_NNY: ok = date(() => haveDate(r, raw.year, n[0], n[1])); break;
    case DX_YMN: ok = date(() => haveDate(r, raw.year, raw.month, n[0])); break;
    case DX_YN: ok = date(() => haveDate(r, raw.year, n[0], 1)); break;
    case DX_YM: ok = date(() => haveDate(r, raw.year, raw.month, 1)); break;
    case TX_N: ok = time(() => raw.timeMark !== -1 && ((r.hour = n[0]), (r.flags |= F_TIME), true)); break;
    case TX_NN: ok = time(() => { r.hour = n[0]; r.minute = n[1]; r.flags |= F_TIME; return true; }); break;
    case TX_NNN: ok = time(() => { r.hour = n[0]; r.minute = n[1]; r.second = n[2]; r.flags |= F_TIME; return true; }); break;
    case DX_DSN:
      if (raw.count !== 1 || r.day !== -1) return false;
      r.day = n[0];
      break;
    case DX_NDS:
      if (r.month === -1 || r.year !== -1) return false;
      r.year = fourDigitYear(n[0]);
      r.day = 1;
      break;
    case DX_NNDS:
      if ((r.flags & F_YEAR) !== 0) {
        if ((r.flags & (F_MONTH | F_DAY)) === 0) { r.year = fourDigitYear(raw.year); ok = setDate(r, r.year, n[0], n[1]); } else ok = false;
      } else if ((r.flags & F_MONTH) !== 0 && (r.flags & F_DAY) === 0) ok = setDate(r, fourDigitYear(n[1]), r.month, n[0]);
      else ok = false;
      break;
  }
  if (!ok) return false;
  if (dps > ERROR) raw.count = 0;
  return true;
}
// 2026년, 12월, 25일, 10時 같은 접미사 (ProcessDateTimeSuffix)
function dateTimeSuffix(r, raw, dtok) {
  const set = (flag, f) => { if ((r.flags & flag) !== 0) return false; r.flags |= flag; f(); return true; };
  switch (dtok.suffix) {
    case S_YEARSUFF: return set(F_YEAR, () => { r.year = raw.year = dtok.num; });
    case S_MONTHSUFF: return set(F_MONTH, () => { r.month = raw.month = dtok.num; });
    case S_DAYSUFF: return set(F_DAY, () => { r.day = dtok.num; });
    case S_HOURSUFF: return set(F_HOUR, () => { r.hour = dtok.num; });
    case S_MINUTESUFF: return set(F_MINUTE, () => { r.minute = dtok.num; });
    case S_SECONDSUFF: return set(F_SECOND, () => { r.second = dtok.num; });
  }
  return true;
}
// 2026-12-25T10:30:00(.fff)(Z, +09:00) (ParseISO8601): T 다음의 시각
function parseISO8601(raw, str, r) {
  str.i--;
  let second = 0, partSecond = 0;
  str.skipWhite();
  let hour = parseDigits(str, 2);
  if (hour === null) throw BAD();
  str.skipWhite();
  if (!str.matchChar(':')) throw BAD();
  str.skipWhite();
  const minute = parseDigits(str, 2);
  if (minute === null) throw BAD();
  str.skipWhite();
  if (str.matchChar(':')) {
    str.skipWhite();
    second = parseDigits(str, 2);
    if (second === null) throw BAD();
    if (str.matchChar('.') || str.matchChar(',')) {
      const [ok, f] = parseFraction(str);
      if (!ok) throw BAD();
      partSecond = f;
      str.i--;
    }
    str.skipWhite();
  }
  if (str.next()) {
    const ch = str.char();
    if (ch === '+' || ch === '-') {
      r.flags |= F_TZ;
      const o = parseTimeZone(str);
      if (o === null) throw BAD();
      r.offset = o;
      str.i--;
    } else if (ch === 'Z' || ch === 'z') {
      r.flags |= F_TZ | F_TZUTC;
      r.offset = 0n;
    } else str.i--;
    str.skipWhite();
    if (str.matchChar('#')) {
      if (!validPunctuation(str)) throw BAD();
      str.skipWhite();
    }
    if (str.matchChar('\0') && !validPunctuation(str)) throw BAD();
    if (str.next()) throw BAD();
  }
  let endOfDay = false;
  if (hour === 24) {
    if (minute !== 0 || second !== 0 || partSecond !== 0) throw BAD();
    hour = 0;
    endOfDay = true;
  }
  const t = toTicks({ era: r.era, year: raw.year, month: raw.num[0], day: raw.num[1], hour, minute, second });
  if (t === null) throw new DtFail('calendar');
  let time = t + BigInt(roundEven(partSecond * 10000000));
  if (time > DT_MAX) throw BAD();
  if (endOfDay) { time += TPD; if (time > DT_MAX) throw BAD(); }
  return zoneAdjust(r, time, false);
}
// DateTime.TryParse(s, InvariantCulture, RoundtripKind): datetime 값, 아니면 null
function dtParse(s) {
  try { return dtParseGeneral(s); } catch (e) { if (e instanceof DtFail) return null; throw e; }
}
function dtParseGeneral(s) {
  if (s.length === 0) return null;
  const r = newResult();
  r.era = 0;
  const raw = { num: [0, 0, 0], count: 0, month: -1, year: -1, dayOfWeek: -1, fraction: -1, timeMark: -1 };
  const dtok = { dtt: D_UNK, suffix: S_UNK, num: 0 };
  const str = new DTString(s);
  str.next();
  let dps = BEGIN, reached = false;
  do {
    if (!lex(dps, str, dtok, raw, r)) return null;
    if (dtok.dtt === D_UNK) continue;
    if (dtok.suffix !== S_UNK) {
      if (!dateTimeSuffix(r, raw, dtok)) return null;
      dtok.suffix = S_UNK;
    }
    if (dtok.dtt === D_NUMLOCALTIME) {
      if (dps === D_YNd || dps === D_YN) return parseISO8601(raw, str, r);
      return null;
    }
    dps = nextState(dps, dtok.dtt);
    if (dps === ERROR) return null;
    if (dps > ERROR) {
      if (!terminalState(dps, r, raw)) return null;
      reached = true;
      dps = BEGIN;
    }
  } while (dtok.dtt !== D_END && dtok.dtt !== D_NUMEND && dtok.dtt !== D_MONTHEND);
  if (!reached) return null;
  // AdjustHour
  if (raw.timeMark === 0) {
    if (r.hour < 0 || r.hour > 12) return null;
    if (r.hour === 12) r.hour = 0;
  } else if (raw.timeMark === 1) {
    if (r.hour < 0 || r.hour > 23) return null;
    if (r.hour < 12) r.hour += 12;
  }
  const timeOnly = r.year === -1 && r.month === -1 && r.day === -1;
  defaultDateTime(r);
  let endOfDay = false;
  if (r.hour === 24) {
    if (r.minute !== 0 || r.second !== 0 || raw.fraction > 0) return null;
    r.hour = 0;
    endOfDay = true;
  }
  let t = toTicks(r);
  if (t === null) return null;
  t = addFraction(t, raw.fraction, endOfDay);
  if (raw.dayOfWeek !== -1 && raw.dayOfWeek !== Number(t / TPD + 1n) % 7) return null;
  return zoneAdjust(r, t, timeOnly);
}

// 형식으로 읽기 (DateTime.ParseExact(s, format, InvariantCulture, RoundtripKind): DoStrictParse, ParseByFormat)
const FMT_ERR = () => new DtFail('format');
// 형식 글자 하나의 값이 이미 있다면 같아야 함 (CheckNewValue)
function checkNew(r, key, v, ch) {
  if (r[key] === -1) r[key] = v;
  else if (r[key] !== v) throw new DtFail('repeat', ch);
}
// MMM, MMMM, ddd, dddd (InvariantCulture: 영어 이름, 대소문자 구분 없음, 다음 글자는 보지 않음)
function matchName(str, names, abbreviated) {
  if (!str.next()) return -1;
  const rest = str.v.slice(str.i);
  if (rest.length < 3 || !/^[\x00-\x7f]{3}/.test(rest)) return -1;
  const head = rest.slice(0, 3).toLowerCase();
  const i = names.findIndex((n) => n.slice(0, 3).toLowerCase() === head);
  if (i < 0) return -1;
  const len = abbreviated ? 3 : names[i].length;
  if (!abbreviated && rest.slice(0, len).toLowerCase() !== names[i].toLowerCase()) return -1;
  str.i += len - 1;
  return i;
}
// 시간대 오프셋 (ParseTimeZoneOffset): z, zz는 시만, zzz 이상은 시:분 또는 시분, 아니면 null
function parseOffset(str, len) {
  if (!str.next()) return null;
  const sign = str.char();
  if (sign !== '+' && sign !== '-') return null;
  let hour, minute = 0;
  if (len <= 2) {
    hour = parseDigits(str, len);
    if (hour === null) return null;
  } else {
    hour = parseDigits(str, 1);
    if (hour === null) return null;
    if (!str.matchText(':')) str.i--;
    minute = parseDigits(str, 2);
    if (minute === null) return null;
  }
  if (minute < 0 || minute >= 60) return null;
  const t = BigInt(hour * 3600 + minute * 60) * TPS;
  return sign === '-' ? -t : t;
}
// ParseFractionExact: maxLen자리 → [maxLen자리를 모두 읽었는지, 값]
function parseFractionExact(str, maxLen) {
  if (!str.nextDigit()) { str.i--; return [false, 0]; }
  let result = str.digit(), n = 1;
  for (; n < maxLen; n++) {
    if (!str.nextDigit()) { str.i--; break; }
    result = result * 10 + str.digit();
  }
  return [n === maxLen, result / 10 ** n];
}
// 형식 글자 하나 (ParseByFormat)
function parseByFormat(str, fmt, info, r) {
  const ch = fmt.char();
  switch (ch) {
    case 'y': {
      const len = fmt.repeatCount();
      if (len <= 2) info.twoDigitYear = true;
      const v = parseDigits(str, len);
      if (v === null) throw BAD();
      checkNew(r, 'year', v, ch);
      break;
    }
    case 'M': {
      const len = fmt.repeatCount();
      let v;
      if (len <= 2) {
        v = parseDigits(str, len);
        if (v === null) throw BAD();
      } else {
        v = matchName(str, MONTH_NAMES, len === 3) + 1;
        if (v === 0) throw BAD();
      }
      checkNew(r, 'month', v, ch);
      break;
    }
    case 'd': {
      const len = fmt.repeatCount();
      if (len <= 2) {
        const v = parseDigits(str, len);
        if (v === null) throw BAD();
        checkNew(r, 'day', v, ch);
      } else {
        const v = matchName(str, DAY_NAMES, len === 3);
        if (v < 0) throw BAD();
        checkNew(info, 'dayOfWeek', v, ch);
      }
      break;
    }
    case 'g': {
      fmt.repeatCount();
      if (!str.next()) throw BAD();
      const era = ['A.D.', 'AD'].find((e) => str.matchWordAt(e));
      if (era === undefined) throw BAD();
      str.i += era.length - 1;
      r.era = 1;
      break;
    }
    case 'h': case 'H': case 'm': case 's': {
      if (ch === 'h') info.hour12 = true;
      const len = fmt.repeatCount();
      const v = parseDigits(str, len < 2 ? 1 : 2);
      if (v === null) throw BAD();
      checkNew(r, ch === 'm' ? 'minute' : ch === 's' ? 'second' : 'hour', v, ch);
      break;
    }
    case 'f': case 'F': {
      const len = fmt.repeatCount();
      if (len > 7) throw BAD();
      const [ok, v] = parseFractionExact(str, len);
      if (!ok && ch === 'f') throw BAD();
      if (r.fraction < 0) r.fraction = v;
      else if (v !== r.fraction) throw new DtFail('repeat', ch);
      break;
    }
    case 't': {
      const len = fmt.repeatCount();
      let mark = -1;
      if (len === 1) {
        if (str.next()) { const c = str.char(); mark = c === 'A' ? 0 : c === 'P' ? 1 : -1; }
      } else if (str.next()) {
        if (str.matchWordAt('AM')) { str.i += 1; mark = 0; } else if (str.matchWordAt('PM')) { str.i += 1; mark = 1; } else str.i--;
      }
      if (mark < 0) throw BAD();
      if (info.timeMark === -1) info.timeMark = mark;
      else if (info.timeMark !== mark) throw new DtFail('repeat', ch);
      break;
    }
    case 'z': {
      const len = fmt.repeatCount();
      const o = parseOffset(str, len);
      if (o === null) throw BAD();
      if ((r.flags & F_TZ) !== 0 && o !== r.offset) throw new DtFail('repeat', 'z');
      r.offset = o;
      r.flags |= F_TZ;
      break;
    }
    case 'Z':
      if ((r.flags & F_TZ) !== 0 && r.offset !== 0n) throw new DtFail('repeat', 'Z');
      r.flags |= F_TZ | F_TZUTC;
      r.offset = 0n;
      str.i++;
      if (!matchWord(str, 'GMT') && !matchWord(str, 'Z')) throw BAD();
      str.i--;
      break;
    case 'K':
      if (str.matchChar('Z')) {
        if ((r.flags & F_TZ) !== 0 && r.offset !== 0n) throw new DtFail('repeat', 'K');
        r.flags |= F_TZ | F_TZUTC;
        r.offset = 0n;
      } else if (str.matchChar('+') || str.matchChar('-')) {
        str.i--;
        const o = parseOffset(str, 3);
        if (o === null) throw BAD();
        if ((r.flags & F_TZ) !== 0 && o !== r.offset) throw new DtFail('repeat', 'K');
        r.offset = o;
        r.flags |= F_TZ;
      }
      break;
    case ':': case '/':
      if (!str.matchChar(ch) && !str.matchText(ch)) throw BAD();
      break;
    case "'": case '"': {
      const q = parseQuote(fmt.v, fmt.i);
      if (q === null) throw new DtFail('quote', ch);
      fmt.i += q[1] - 1;
      for (let k = 0; k < q[0].length; k++) if (!str.matchChar(q[0][k])) throw BAD();
      break;
    }
    case '%':
      if (fmt.i >= fmt.len - 1 || fmt.v[fmt.i + 1] === '%') throw new DtFail('spec', fmt.v);
      break;
    case '\\':
      if (!fmt.next()) throw new DtFail('spec', fmt.v);
      if (!str.matchChar(fmt.char())) throw BAD();
      break;
    case '.':
      if (!str.matchChar(ch)) {
        if (fmt.matchChar('F')) { fmt.repeatCount(); break; }
        throw BAD();
      }
      break;
    default:
      if (fmt.matchWordAt('GMT')) {
        fmt.i += 2;
        r.flags |= F_TZ;
        r.offset = 0n;
        if (!str.matchText('GMT')) throw BAD();
      } else if (!str.matchChar(ch)) throw BAD();
      break;
  }
}
// DateTime.ParseExact: datetime 값 (실패하면 DtFail)
function dtParseExactCore(s, format) {
  const r = newResult();
  if (s.length === 0) throw BAD();
  if (format.length === 0) throw new DtFail('spec', '');
  if (format.length === 1) {
    // ExpandPredefinedFormat: 'U'는 UTC로 읽음
    const pattern = DT_STANDARD[format];
    if (pattern === undefined) throw FMT_ERR();
    if (format === 'U') { r.flags |= F_TZ | F_TZUTC; r.offset = 0n; }
    format = pattern;
  }
  const info = { dayOfWeek: -1, timeMark: -1, hour12: false, twoDigitYear: false };
  const fmt = new DTString(format), str = new DTString(s);
  while (fmt.next()) parseByFormat(str, fmt, info, r);
  if (str.i < str.len - 1) throw BAD();
  if (info.twoDigitYear) {
    if (r.year >= 100) throw BAD();
    r.year = fourDigitYear(r.year);
  }
  if (info.hour12) {
    if (info.timeMark === -1) info.timeMark = 0;
    if (r.hour > 12) throw BAD();
    if (info.timeMark === 0) { if (r.hour === 12) r.hour = 0; } else r.hour = r.hour === 12 ? 12 : r.hour + 12;
  } else if ((info.timeMark === 0 && r.hour >= 12) || (info.timeMark === 1 && r.hour < 12)) throw BAD();
  const timeOnly = r.year === -1 && r.month === -1 && r.day === -1;
  defaultDateTime(r);
  let endOfDay = false;
  if (r.hour === 24) {
    if (r.minute !== 0 || r.second !== 0 || r.fraction > 0) throw BAD();
    r.hour = 0;
    endOfDay = true;
  }
  let t = toTicks(r);
  if (t === null) throw new DtFail('calendar');
  t = addFraction(t, r.fraction, endOfDay);
  if (info.dayOfWeek !== -1 && info.dayOfWeek !== Number(t / TPD + 1n) % 7) throw new DtFail('dayofweek');
  return zoneAdjust(r, t, timeOnly);
}
function dtParseExact(s, format) {
  try { return dtParseExactCore(s, format); } catch (e) {
    if (e instanceof DtFail) throw new NetParseError(dtFailMessage(e, s));
    throw e;
  }
}

// ── 전역 명령어 (DateTimeCommands.cs의 AddDateTimeCommands) ──
const DT_ARGS = "datetime 다음에는 (틱), (연 월 일), (연 월 일 시 분 초), (연 월 일 시 분 초 밀리초) 중 하나가 오고, 마지막에 종류('local', 'utc', 'unspecified')를 넣을수 있습니다.";
const TS_ARGS = 'timespan 다음에는 (틱), (시 분 초), (일 시 분 초), (일 시 분 초 밀리초) 중 하나가 와야 합니다.';
// datetime (틱) / (연 월 일) / (연 월 일 시 분 초) / (... 밀리초), 마지막에 종류 (C#의 DateTime 생성자)
function createDateTime(args) {
  const name = 'datetime';
  let count = args.length, kind = 0;
  if (count > 0 && typeof args[count - 1] === 'string') { kind = parseKind(args[count - 1], name); count--; }
  if (count === 0) return mkDT(0n, kind);
  if (count === 1) {
    const t = integerArg(args[0], name);
    if (t < 0n || t > DT_MAX) throw rangeErr(name, "Ticks must be between DateTime.MinValue.Ticks and DateTime.MaxValue.Ticks. (Parameter 'ticks')");
    return mkDT(t, kind);
  }
  if (count !== 3 && count !== 6 && count !== 7) throw err(DT_ARGS);
  const v = [];
  for (let i = 0; i < count; i++) v.push(int32Arg(args[i], name));
  const date = dateTicks(v[0], v[1], v[2]);
  if (date === null) throw rangeErr(name, NET_YMD);
  if (count === 3) return mkDT(date, kind);
  const time = timeTicks(v[3], v[4], v[5]);
  if (time === null) throw rangeErr(name, NET_HMS);
  let t = date + time;
  if (count === 7) {
    if (v[6] < 0 || v[6] > 999) throw rangeErr(name, NET_RANGE('millisecond', 0, 999));
    t += BigInt(v[6]) * TPMS;
  }
  return mkDT(t, kind);
}
// timespan (틱) / (시 분 초) / (일 시 분 초) / (일 시 분 초 밀리초) (C#의 TimeSpan 생성자)
function createTimeSpan(args) {
  const name = 'timespan';
  switch (args.length) {
    case 0: return mkTS(0n);
    case 1: return mkTS(integerArg(args[0], name));
    case 3: {
      const [h, m, s] = args.map((a) => BigInt(int32Arg(a, name)));
      const total = h * 3600n + m * 60n + s;
      if (total > 922337203685n || total < -922337203685n) throw rangeErr(name, NET_TS_LONG);
      return mkTS(total * TPS);
    }
    case 4: case 5: {
      const [d, h, m, s, ms = 0n] = args.map((a) => BigInt(int32Arg(a, name)));
      // C#처럼 마이크로초로 합친 값이 넘치면 감김 (unchecked)
      const total = BigInt.asIntN(64, d * 86400000000n + h * 3600000000n + m * 60000000n + s * 1000000n + ms * 1000n);
      if (total > 922337203685477580n || total < -922337203685477580n) throw rangeErr(name, NET_TS_LONG);
      return mkTS(total * 10n);
    }
    default: throw err(TS_ARGS);
  }
}
// (문자열) 또는 (문자열) (형식)
function parseArgs(args, name) {
  if (args.length < 1 || args.length > 2 || typeof args[0] !== 'string' || (args.length === 2 && typeof args[1] !== 'string'))
    throw err(`${name} 다음에는 읽을 문자열과, 필요하다면 형식 문자열이 와야 합니다.`);
  return [args[0], args.length === 2 ? args[1] : null];
}
// 읽은 값, 실패하면 [null, .NET 메시지 또는 null]
function tryParse(args, name, general, exact) {
  const [text, format] = parseArgs(args, name);
  if (format === null) return [general(text), null];
  try { return [exact(text, format), null]; } catch (e) {
    if (e instanceof NetParseError) return [null, e.message];
    throw e;
  }
}
function tsParseGeneral(text) {
  try { return tsParseStandard(text, 3); } catch (e) { if (e instanceof NetParseError) return null; throw e; }
}
function readOnly(name, get) {
  return { kind: 'var', get, set: () => { throw err(`'${name}'은/는 읽기 전용이므로 값을 대입할수 없습니다.`); } };
}
function addDateTime(host) {
  const fn = (name, f) => host.set(name, { kind: 'func', fn: f });
  fn('datetime', createDateTime);
  host.set('datetime.now', readOnly('datetime.now', () => toLocal(nowTicks())));
  host.set('datetime.utcnow', readOnly('datetime.utcnow', () => mkDT(nowTicks(), 1)));
  host.set('datetime.today', readOnly('datetime.today', () => { const d = toLocal(nowTicks()); return mkDT(d.$t - d.$t % TPD, d.$k); }));
  host.set('datetime.min', readOnly('datetime.min', () => mkDT(0n, 0)));
  host.set('datetime.max', readOnly('datetime.max', () => mkDT(DT_MAX, 0)));
  host.set('datetime.unixepoch', readOnly('datetime.unixepoch', () => mkDT(EPOCH_TICKS, 1)));
  const parse = (name, general, exact, what, make) => {
    fn(name + '.parse', (args) => {
      const [v, message] = tryParse(args, name + '.parse', general, exact);
      if (v === null) throw err(`${name}.parse: ${what} 형식이 올바르지 않습니다: "${args[0]}"${message === null ? '' : ` (${message})`}`);
      return v;
    });
    fn(name + '.tryparse', (args) => tryParse(args, name + '.tryparse', general, exact)[0]);
  };
  parse('datetime', dtParse, dtParseExact, '날짜/시간');
  const unix = (name, unit, min, max) => fn(name, (args) => {
    const v = integerArg(one(args, name), name);
    if (v < min || v > max) throw rangeErr(name, NET_RANGE(unit, min, max, v));
    return mkDT(EPOCH_TICKS + v * (unit === 'seconds' ? TPS : TPMS), 1);
  });
  unix('datetime.fromunixtimeseconds', 'seconds', -62135596800n, 253402300799n);
  unix('datetime.fromunixtimemilliseconds', 'milliseconds', -62135596800000n, 253402300799999n);
  fn('datetime.isleapyear', (args) => {
    const y = int32Arg(one(args, 'datetime.isleapyear'), 'datetime.isleapyear');
    if (y < 1 || y > 9999) throw rangeErr('datetime.isleapyear', NET_YEAR);
    return isLeap(y);
  });
  fn('datetime.daysinmonth', (args) => {
    const name = 'datetime.daysinmonth';
    if (args.length !== 2) throw err(`${name} 다음에는 연과 월이 와야 합니다.`);
    const y = int32Arg(args[0], name), m = int32Arg(args[1], name);
    if (m < 1 || m > 12) throw rangeErr(name, `Month must be between one and twelve. (Parameter 'month')\nActual value was ${m}.`);
    if (y < 1 || y > 9999) throw rangeErr(name, NET_YEAR);
    return daysIn(y, m);
  });
  fn('timespan', createTimeSpan);
  host.set('timespan.zero', readOnly('timespan.zero', () => mkTS(0n)));
  host.set('timespan.min', readOnly('timespan.min', () => mkTS(TS_MIN)));
  host.set('timespan.max', readOnly('timespan.max', () => mkTS(TS_MAX)));
  for (const [unit, ticks] of [['days', TPD], ['hours', TPH], ['minutes', TPM], ['seconds', TPS], ['milliseconds', TPMS], ['ticks', 1n]]) {
    const name = 'timespan.from' + unit;
    fn(name, (args) => mkTS(ticksFrom(one(args, name), ticks, name)));
  }
  parse('timespan', tsParseGeneral, tsParseExact, '시간 간격');
}
