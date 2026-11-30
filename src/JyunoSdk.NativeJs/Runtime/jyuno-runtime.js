// Jyuno Native JS 런타임 (JyunoSdk): Jyuno의 값 모델과 내장 함수를 JavaScript로 옮긴 것
//
//
// 값 표현 (Jyuno → JS)
//   null            → null
//   bool            → true / false
//   int (C# long)   → 정수인 number (±2^53 안), 그 밖의 long 범위는 BigInt
//   double          → 정수가 아닌 number(NaN, ±Infinity 포함), 정수 값인 double(3.0, -0.0)만 JDouble 상자
//                     → "정수인 number = int"라는 규칙 하나로 int/double을 구별하면서, 흔한 경우는 상자 없이 계산
//   string          → string (C#과 JS 모두 UTF-16이라 길이/인덱스/비교가 같음)
//   배열/리스트       → JList { e: 원소 타입, fixed: 배열인지, a: JS 배열 }
//   func로 만든 함수  → JS 함수 (Jyuno에서 함수는 값으로 넘길수 없으므로 변수 값과 섞이지 않음)


const U = Symbol('undefined-slot'); // 아직 만들어지지 않았거나 삭제된 변수 칸

// ───────────── 메모리 한도 (JyunoSdk 0.6.0, Jyuno 1.7.0의 MemoryLimit) ─────────────
// V8은 힙이 부족하면 잡을수 없는 오류로 프로세스(브라우저라면 탭)를 끝내므로, 그 전에 JyunoError로 멈춤
// - 런타임이 값을 만들때마다 어림 크기를 used에 더하고(memAlloc), used가 next를 넘으면 붙잡고 있는 값을 따라가서 잼(memCheck)
//   (JS에는 할당량을 읽는 API가 없으므로, 할당은 런타임이 직접 셈. 버려진 값은 재지 않으므로 한도와 비교하지 않음)
// - 붙잡고 있는 값: 생성 코드가 함수/반복 한번마다 등록한 변수 읽기 함수(roots)와 계산 중인 큰 값(temps)에서 시작
//   (MemoryGuard로 변환한 코드만 roots를 등록함. 아니라면 큰 값 하나를 만들기 전의 확인만 함)
// - 1MB보다 큰 값은 만들기 전에 크기를 계산해서 확인(memReserve). 붙잡고 있는 값은 한도를 약 1MB까지 넘을수 있음
const MEM_MIN_STEP = 1 << 20, MEM_HOLD = 1 << 12;
// 기본 한도: 어림 크기는 V8의 실제 크기보다 작을수 있으므로(짧은 문자열이 많다면 약 2배), 모바일 브라우저도 견딜수 있게 넉넉히 작게
const DEFAULT_MEMORY_LIMIT = 256 * 1024 * 1024;
const MEM = { limit: 0, guard: false, used: 0, next: Infinity, live: 0, roots: [], temps: [] };
function memAlloc(bytes) { if ((MEM.used += bytes) >= MEM.next) memCheck(0); }
function memReserve(bytes) {
  if (MEM.limit === 0 || bytes < MEM_MIN_STEP) return;
  if (MEM.live + MEM.used + bytes > MEM.limit) memCheck(bytes);
}
// 변수에 넣기 전의 큰 값(4KB 이상): 그 값을 만든 함수를 감싼 반복문의 다음 반복까지 잴 때 포함
// (반복문이 없는 함수는 변수를 등록하지 않으므로, 그 함수의 변수에 담긴 큰 값도 여기서 셈)
function memHold(v, bytes) { if (MEM.limit !== 0 && bytes >= MEM_HOLD) MEM.temps.push(v); return v; }
const memMB = (b) => `${Math.round(b / 104857.6) / 10}MB`;
function memCheck(extra) {
  // 변수를 알수 없는 코드(MemoryGuard 없이 변환)라면 만든 양을 그대로 씀
  const live = MEM.guard ? memMeasure() : MEM.live + MEM.used;
  MEM.live = live;
  MEM.used = 0;
  MEM.next = MEM.guard ? Math.max(MEM_MIN_STEP, Math.min(live * 4, MEM.limit - live)) : Infinity;
  if (live + extra > MEM.limit) {
    MEM.next = MEM_MIN_STEP; // 오류를 잡고 계속 실행하더라도 곧 다시 잼
    throw new JyunoLimitError(extra > 0
      ? `메모리 한도를 넘었습니다. (한도 ${memMB(MEM.limit)}, 사용중 약 ${memMB(live)}, 새로 만들 값 약 ${memMB(extra)})`
      : `메모리 한도를 넘었습니다. (한도 ${memMB(MEM.limit)}, 사용중 약 ${memMB(live)})`);
  }
  if (!MEM.guard) MEM.live = 0; // 버려진 값을 알수 없으므로 누적하지 않음 (큰 값 하나만 확인)
}
// 붙잡고 있는 값의 어림 크기 (64비트 V8 기준, 공유된 값은 한번만, 재귀 대신 스택)
function memMeasure() {
  const seen = new Set(), stack = [];
  let total = 0;
  const visit = (v) => {
    switch (typeof v) {
      // JS에서는 같은 내용의 문자열이 같은 객체인지 알수 없으므로 담긴 곳마다 셈 (같은 긴 문자열을 여러 곳에 담았다면 실제보다 크게 셈)
      case 'string': total += 24 + 2 * v.length; return;
      case 'number': if (!Number.isInteger(v) || v > 1073741823 || v < -1073741824) total += 16; return;
      case 'bigint': total += 24; return;
      case 'object':
        if (v === null) return;
        // 구조체 값은 담을 때마다 복사되므로(own) 한 곳에만 있음: 같은 값인지 확인하지 않음 (가장 많은 값이라서 재는 시간이 크게 줄어듦)
        if (v instanceof JStruct) { stack.push(v); return; }
        if (!seen.has(v)) { seen.add(v); stack.push(v); }
        return;
    }
  };
  for (const r of MEM.roots) if (typeof r === 'function') for (const v of r()) visit(v);
  for (const v of MEM.temps) visit(v);
  while (stack.length !== 0) {
    const o = stack.pop();
    if (o instanceof JList) {
      const a = o.a;
      total += 48 + 8 * a.length;
      if (o.e === 'object' || o.e === 'string' || o.e === 'double') for (let i = 0; i < a.length; i++) visit(a[i]);
    } else if (o instanceof JStruct) {
      // 필드는 만들어진 순서($o)에 있는 속성 (구조체 함수는 함수라서 세지 않음, $o는 복사본끼리 공유)
      const order = o.$o;
      total += 32 + 8 * order.length;
      visit(order);
      for (let i = 0; i < order.length; i++) visit(o[order[i]]);
    } else if (Array.isArray(o)) {
      // push로 늘어난 작은 배열(구조체의 $o 등)은 여유 공간이 있음
      total += 32 + 8 * (o.length + (o.length >> 1) + 16);
      for (let i = 0; i < o.length; i++) visit(o[i]);
    } else if (o instanceof JDouble) total += 16;
    else if (o instanceof JConst || o instanceof Early) { total += 16; visit(o.v); }
    else total += 16; // 호스트가 넘긴 객체는 안을 따라가지 않음
  }
  return total;
}

class JDouble { constructor(v) { this.v = v; } }
class JList { constructor(e, fixed, a) { this.e = e; this.fixed = fixed; this.a = a; memAlloc(48 + 8 * a.length); if (a.length >= 512) memHold(this, 8 * a.length); } }
class JConst { constructor(v) { this.v = v; } }   // (상수) = (이름) 으로 만든 상수
class Early { constructor(v) { this.v = v; } }     // 괄호 안의 식이 ')' 전에 끝남 (C#의 EarlyEnd)
const EARLY_NULL = new Early(null);
// 구조체 값 (Jyuno 1.5.0). 구조체마다 생성 코드가 이 클래스를 상속한 클래스를 만듦
// - 필드/구조체 함수는 'f_' + 이름 속성 (아직 없다면 U), $o는 만들어진 순서의 속성 이름 (생성이 끝나면 바뀌지 않으므로 복사본과 공유)
// - 프로토타입: $name(구조체 이름), $line(struct 줄, 같은 구조체인지 비교), $jn(속성 이름 → Jyuno 이름), $copy(m)(깊은 복사)
class JStruct {
  constructor() { memAlloc(96); }
  get typeName() { return this.$name; }
  fieldProps() { const r = []; for (const p of this.$o) { const v = this[p]; if (v !== U && !isMember(v)) r.push(p); } return r; }
  get fieldNames() { return this.fieldProps().map((p) => this.$jn[p]); }
  field(name) { for (const p of this.fieldProps()) if (this.$jn[p] === name) { const v = this[p]; return v instanceof JConst ? v.v : v; } return undefined; }
}
// ───────────── 함수 값 (Jyuno 1.10.0) ─────────────
// 함수 값은 JS 함수: 사용자 함수와 구조체 생성자는 그 함수($fx: 'func 이름', 'struct 이름'), 내장/호스트 함수는 감싼 함수,
// 구조체 함수는 구조체 값에 묶은 함수 ($self: 묶인 구조체 값, $m: 구조체 함수, 같은 구조체 값의 같은 함수는 같은 함수 값)
// 구조체 값의 속성 중 $fx가 없는 함수(구조체 함수, datetime의 함수)는 필드가 아님 ($fx가 있다면 필드에 담은 함수 값)
const isMember = (v) => typeof v === 'function' && v.$fx === undefined;
const BOUND = new WeakMap();
function boundMethod(self, m, fx) {
  let methods = BOUND.get(self);
  if (methods === undefined) BOUND.set(self, (methods = new Map()));
  let f = methods.get(m);
  if (f === undefined) {
    f = function (...a) { return m.apply(self, a); };
    f.$self = self; f.$m = m; f.$fx = fx;
    methods.set(m, f);
  }
  return f;
}
// 내장/호스트 함수의 함수 값 (같은 함수는 같은 함수 값)
const BUILTIN_VALUES = new Map(), HOST_VALUES = new WeakMap();
function builtinValue(name) {
  let f = BUILTIN_VALUES.get(name);
  if (f === undefined) { const b = builtins[name]; f = (...a) => b(a); f.$fx = 'func ' + name; BUILTIN_VALUES.set(name, f); }
  return f;
}
function hostValue(fn, name) {
  let f = HOST_VALUES.get(fn);
  if (f === undefined) { f = (...a) => fn(a); f.$fx = 'func ' + name; HOST_VALUES.set(fn, f); }
  return f;
}
// 깊은 복사에서 필드 값 하나 (리스트는 새로 만들고, 리스트 안의 구조체 값은 바뀌지 않으므로 공유)
// from, to: 복사하고 있는 구조체 값과 복사본 (from에 묶인 함수 값은 to에 묶음, Jyuno 1.10.0의 copy_value)
function copyValue(v, m, from, to) {
  if (typeof v !== 'object' || v === null) return typeof v === 'function' && from !== undefined && v.$self === from ? boundMethod(to, v.$m, v.$fx) : v;
  if (v instanceof JStruct) return v.$copy(m);
  if (v instanceof JList) {
    const done = m.get(v);
    if (done !== undefined) return done;
    const c = new JList(v.e, v.fixed, v.a.slice());
    m.set(v, c);
    if (v.e === 'object') for (let i = 0; i < c.a.length; i++) {
      const x = c.a[i];
      if (x instanceof JList) c.a[i] = copyValue(x, m, from, to);
      else if (typeof x === 'function' && from !== undefined && x.$self === from) c.a[i] = boundMethod(to, x.$m, x.$fx);
    }
    return c;
  }
  return v;
}
// 변수, 필드, 컬렉션에 넣을 때: 구조체 값이라면 복사본
// 복사 한번 안에서 같은 리스트는 같은 복사본 (C#의 copied 사전). 복사는 사용자 코드를 실행하지 않으므로 사전 하나를 재사용
const COPIED = new Map();
function copyStruct(v) { const c = v.$copy(COPIED); if (COPIED.size !== 0) COPIED.clear(); return c; }
const own = (v) => (v instanceof JStruct ? copyStruct(v) : v);

// 구조체가 다시 정의한 연산자 (Jyuno 1.6.0의 'func +' 등): 구조체 함수처럼 'f_' + 이름을 바꾼 속성 ('+' → f__002b)
// 이름에는 연산자 글자가 들어갈수 없으므로 필드/구조체 함수와 겹치지 않고, 필드가 아니므로 $o에는 없음
const OPS = {};
for (const s of ['+', '-', '*', '/', '%', '<<', '>>', '<', '>', '<=', '>=', '==', '!=', '&', '|', '^', '!', '~']) OPS[s] = 'f_' + Array.from(s, (c) => '_' + c.charCodeAt(0).toString(16).padStart(4, '0')).join('');
const OP_EQ = OPS['=='], OP_NE = OPS['!='];
// v가 연산자(sym)를 다시 정의한 구조체 값이라면 그 구조체 함수
function opFn(v, sym) {
  if (v instanceof JStruct) { const f = v[OPS[sym]]; if (typeof f === 'function') return f; }
  return undefined;
}
// 연산자 함수는 받는 값(왼쪽 값)의 복사본에서 실행 (함수가 필드를 바꿔도 원래 값은 그대로)
const callOp = (v, f, args) => f.apply(copyStruct(v), args);
const NOOV = Symbol('no-overload');
function ov(v, sym, arg) { const f = opFn(v, sym); return f === undefined ? NOOV : callOp(v, f, [arg]); }
// Overloads.cs: 다시 정의한 비교 연산자로 비교 (없다면 undefined)
// a > b → b < a, a < b → b > a, a <= b → !(a > b), a >= b → !(a < b)
function ovLess(a, b) { let r = ov(a, '<', b); if (r === NOOV) r = ov(b, '>', a); return r === NOOV ? undefined : truthy(r); }
function ovGreater(a, b) { let r = ov(a, '>', b); if (r === NOOV) r = ov(b, '<', a); return r === NOOV ? undefined : truthy(r); }
// 정렬 등에서 쓰는 순서 (Overloads.Order)
function ovOrder(a, b) {
  const less = ovLess(a, b);
  if (less === undefined) return undefined;
  if (less) return -1;
  return ovLess(b, a) === true ? 1 : 0;
}
// JyunoCommands.overloaded: 첫 인자가 연산자를 다시 정의한 구조체 값이라면 첫 두 인자를 그 연산자로 계산하고 나머지를 이어서 계산 (아니라면 NOOV)
function overloaded(args, sym, again) {
  if (args.length < 2) return NOOV;
  const f = opFn(args[0], sym);
  if (f === undefined) return NOOV;
  const r = callOp(args[0], f, [args[1]]);
  return args.length === 2 ? r : again([r, ...args.slice(2)]);
}

// C#의 JyunoException 및 .NET 예외 (netType: 플레이그라운드에 보여줄 예외 타입 이름, JyunoException이면 null)
class JyunoError extends Error {
  constructor(message, netType = null) { super(message); this.netType = netType; }
}
// 스크립트의 catch로 잡을수 없는 오류 (Jyuno 1.7.0의 JyunoLimitException: 메모리 한도, 호출 깊이 / Native JS 제약)
class JyunoLimitError extends JyunoError {}
// throw (값)으로 던진 값 (Jyuno 1.7.0의 JyunoThrownException). 메시지는 잡히지 않았을 때만 만듦 (큰 리스트일수 있음)
// 오류 줄(jyunoLine)은 변환한 코드가 직접 넘기므로 스택을 모으지 않음 ($thrown, 스택을 모으면 던지고 잡는 비용이 3배)
class JyunoThrown extends JyunoError {
  constructor(value, line = -1) { super(''); this.value = value; this.jyunoLine = line; }
}
// JyunoThrownException.Message: 문자열은 그대로, 그 밖의 값은 Values.Show
function thrownMessage(v) {
  if (typeof v === 'string') return v;
  try { return show(v); } catch (e) { return '(문자열로 바꿀수 없는 값)'; }
}
// runtime.exit (Jyuno 1.8.0의 JyunoExitException): 스크립트의 catch로 잡을수 없고 ttl도 그대로 빠져나가며, run()이 그 값을 돌려주며 끝남 (최상위의 return과 같음)
class JyunoExit { constructor(value) { this.value = value; } }
class GrammarSignal extends Error {
  constructor(line, message) { super(message); this.line = line; }
}
class HostVar { constructor(get, set) { this.get = get; this.set = set; } }

const MAXS = Number.MAX_SAFE_INTEGER;
const STRING_MAX = 1 << 29; // Strings.MaxLength: mul의 반복, padleft/padright로 만들수 있는 문자열의 최대 길이
const BMAX = 9007199254740991n;
const LONG_MIN = -9223372036854775808n;

// BigInt를 long 범위로 순환시키고, 안전한 범위면 number로
function big2(b) {
  b = BigInt.asIntN(64, b);
  return (b <= BMAX && b >= -BMAX) ? Number(b) : b;
}
// double 연산 결과를 Jyuno double로 (정수 값이면 상자)
const D = (x) => (Number.isInteger(x) ? new JDouble(x) : x);

const isInt = (v) => (typeof v === 'number' ? Number.isInteger(v) : typeof v === 'bigint');
// Values.TryGetInteger: 정수면 number|bigint, 아니면 undefined
function tryInt(v) {
  if (typeof v === 'number') return Number.isInteger(v) ? v : undefined;
  if (typeof v === 'bigint') return v;
  return undefined;
}
// Values.TryGetReal: 숫자면 JS number, 아니면 undefined
function tryReal(v) {
  if (typeof v === 'number') return v;
  if (v instanceof JDouble) return v.v;
  if (typeof v === 'bigint') return Number(v);
  return undefined;
}

const nullError = () => new JyunoError('null을 처리할수 없습니다.');

// ───────────── ttl (시간 제한 블록, Jyuno 1.7.0) ─────────────
// 생성 코드는 ttl 블록 안과 감시용 함수 사본에서 반복 한번, 함수 호출 한번마다 카운터($tk)를 줄이고,
// 0 아래로 내려가면 $tick이 시계를 읽음 (시계 읽기는 V8에서 약 60ns라서 매번 읽지 않음)
// 카운터는 시계를 읽는 간격이 약 TTL_SLICE ms가 되도록 늘리고 줄임 (블록에 들어올 때마다 1부터)
const TTL_SLICE = 0.05, TTL_MAX_BUDGET = 1 << 14;
const clockNow = typeof performance === 'object' && performance && typeof performance.now === 'function' ? () => performance.now() : () => Date.now();
const TTL = {
  now: clockNow,
  // ttl (초): 인자를 검사하고 상태를 만듦 { deadline, eff: 바깥 ttl까지 포함한 가장 빠른 제한 시각, outer }
  open(args, outer) {
    if (args.length === 0) throw new JyunoError('ttl 다음에는 제한 시간(초)이 와야 합니다.');
    if (args.length > 1) throw new JyunoError('ttl 다음에는 제한 시간(초) 하나만 와야 합니다.');
    const seconds = tryReal(args[0]);
    if (seconds === undefined || Number.isNaN(seconds)) throw new JyunoError(`ttl의 제한 시간은 숫자(초)여야 합니다. ('${show(args[0])}')`);
    const now = clockNow();
    const deadline = seconds <= 0 ? now : now + seconds * 1000;
    TTL.last = now;
    TTL.budget = 1;
    return { deadline, eff: outer === null ? deadline : Math.min(deadline, outer.eff), outer };
  },
  // 제한 시각이 지났다면 그 ttl 중 가장 바깥의 것을 던지고(그 ttl 블록이 잡음), 아니라면 다음 확인까지의 카운터
  tick(s, now) {
    if (now >= s.eff) {
      let target = s;
      for (let x = s; x !== null; x = x.outer) if (now >= x.deadline) target = x;
      throw target;
    }
    const dt = now - TTL.last;
    TTL.last = now;
    let b = TTL.budget;
    if (dt < TTL_SLICE) { if (b < TTL_MAX_BUDGET) b *= 2; }
    else if (dt > 2 * TTL_SLICE) b = Math.max(1, Math.floor(b * TTL_SLICE / dt));
    TTL.budget = b;
    return b;
  },
  last: 0,
  budget: 1,
};
const err = (m, t = null) => new JyunoError(m, t);

// ───────────── 문자열 변환 (Convert.ToString(value, InvariantCulture)) ─────────────

// .NET Core 3.0+의 double.ToString(): 가장 짧은 왕복 표현, 지수가 17 이상이거나 -5 이하면 과학 표기 (1E+17, 1E-05)
function fmtDouble(x) {
  if (x !== x) return 'NaN';
  if (x === Infinity) return 'Infinity';
  if (x === -Infinity) return '-Infinity';
  if (x === 0) return Object.is(x, -0) ? '-0' : '0';
  const sign = x < 0 ? '-' : '';
  const s = Math.abs(x).toExponential();
  const ei = s.indexOf('e');
  const mant = s.slice(0, ei);
  const e = +s.slice(ei + 1);
  if (e >= 17 || e <= -5) {
    const ae = Math.abs(e);
    return sign + mant + 'E' + (e < 0 ? '-' : '+') + (ae < 10 ? '0' + ae : ae);
  }
  const digits = mant.replace('.', '');
  if (e >= 0) {
    if (digits.length <= e + 1) return sign + digits + '0'.repeat(e + 1 - digits.length);
    return sign + digits.slice(0, e + 1) + '.' + digits.slice(e + 1);
  }
  return sign + '0.' + '0'.repeat(-e - 1) + digits;
}

const ELEM_NAME = { long: 'Int64', double: 'Double', string: 'String', bool: 'Boolean', object: 'Object' };

function str(v) {
  if (typeof v === 'string') return v;
  if (typeof v === 'number') return Number.isInteger(v) ? String(v) : fmtDouble(v);
  if (v === null || v === undefined) return '';
  if (v === true) return 'True';
  if (v === false) return 'False';
  if (v instanceof JDouble) return fmtDouble(v.v);
  if (typeof v === 'bigint') return v.toString();
  if (v instanceof JList) return listText(v);
  if (v instanceof JStruct) return structText(v);
  if (typeof v === 'function') return v.$fx ?? 'func'; // 함수 값 (Jyuno 1.10.0)
  return String(v);
}
// Values.Text (Jyuno 1.6.2): 배열/리스트는 [1, 2, 3], 원소의 null은 "null", 자기 자신을 담은 배열/리스트는 [...]
const LISTING = new Set();
let LIST_TEXT = 0; // 지금 만들고 있는 문자열의 길이 (같은 리스트를 여러번 담은 값은 매우 길어질수 있음)
function listText(l) {
  if (LISTING.has(l)) return '[...]';
  const outer = LISTING.size === 0;
  if (outer) LIST_TEXT = 0;
  LISTING.add(l);
  try {
    const parts = new Array(l.a.length);
    for (let i = 0; i < parts.length; i++) {
      const t = show(l.a[i]);
      parts[i] = t;
      // 원소 문자열의 길이만 더함 (안쪽 리스트의 원소는 그 리스트에서 더했으므로)
      if (l.a[i] instanceof JList) continue;
      if ((LIST_TEXT += t.length + 2) > STRING_MAX) throw err(`문자열이 너무 깁니다. (최대 536,870,912자)`);
    }
    const r = '[' + parts.join(', ') + ']';
    if (outer) memAlloc(2 * r.length);
    else if (r.length >= MEM_HOLD) memReserve(4 * LIST_TEXT);
    return r;
  } finally { LISTING.delete(l); }
}
// StructValue.ToString: 'person { name = Jyunni, rating = 2424 }' (내장 구조체 값은 자기 문자열, Jyuno 1.9.0의 datetime, timespan)
function structText(v) {
  if (v.$text !== undefined) return v.$text();
  const props = v.fieldProps();
  if (props.length === 0) return `${v.$name} { }`;
  return `${v.$name} { ${props.map((p) => { const x = v[p]; return `${v.$jn[p]} = ${show(x instanceof JConst ? x.v : x)}`; }).join(', ')} }`;
}
const show = (v) => (v === null ? 'null' : str(v)); // $"{v ?? "null"}"

// ───────────── 참/거짓 (Parser.IsTrue) ─────────────
function truthy(v) {
  if (v === true) return true;
  if (v === false || v === null) return false;
  if (typeof v === 'number') return v !== 0;
  if (typeof v === 'string') return v !== '';
  if (v instanceof JDouble) return v.v !== 0;
  return true;
}

// ───────────── 정수 연산 (long, 넘치면 순환) ─────────────
function iadd(a, b) {
  if (typeof a === 'number' && typeof b === 'number') { const r = a + b; if (r <= MAXS && r >= -MAXS) return r; }
  return big2(BigInt(a) + BigInt(b));
}
function isub(a, b) {
  if (typeof a === 'number' && typeof b === 'number') { const r = a - b; if (r <= MAXS && r >= -MAXS) return r; }
  return big2(BigInt(a) - BigInt(b));
}
function imul(a, b) {
  if (typeof a === 'number' && typeof b === 'number') { const r = a * b; if (r <= MAXS && r >= -MAXS) return r + 0; }
  return big2(BigInt(a) * BigInt(b));
}
function idiv(a, b) {
  if (b == 0) throw err('0으로 나눌수 없습니다.'); // eslint-disable-line eqeqeq
  if (typeof a === 'number' && typeof b === 'number') return (a - a % b) / b + 0;
  a = BigInt(a); b = BigInt(b);
  // long.MinValue / -1은 long으로 나타낼수 없음 (Values.arithmetic, Jyuno 1.6.2)
  if (a === LONG_MIN && b === -1n) throw err(`정수 나눗셈의 결과가 정수의 범위를 벗어났습니다. (${a} / ${b})`);
  return big2(a / b);
}
function imod(a, b) {
  if (b == 0) throw err('0으로 나눌수 없습니다.'); // eslint-disable-line eqeqeq
  if (typeof a === 'number' && typeof b === 'number') return (a % b) + 0;
  a = BigInt(a); b = BigInt(b);
  if (a === LONG_MIN && b === -1n) return 0;
  return big2(a % b);
}
// Values.arithmetic (Jyuno 1.6.2): 숫자가 아닌 값의 사칙연산은 Jyuno 오류 (null은 nullError)
function arithError(op, a, b) {
  if (a === null || b === null) return nullError();
  return err(`'${op}' 연산은 숫자끼리만 할수 있습니다. ('${show(a)}' ${op} '${show(b)}')`);
}

// Values.Add / Multiply / Divide / Modulo (+ dynamic으로 계산하던 나머지 경우)
function vadd(a, b) {
  if (typeof a === 'number' && typeof b === 'number') {
    if (Number.isInteger(a) && Number.isInteger(b)) { const r = a + b; return (r <= MAXS && r >= -MAXS) ? r : big2(BigInt(a) + BigInt(b)); }
    return D(a + b);
  }
  const ia = tryInt(a), ib = tryInt(b);
  if (ia !== undefined && ib !== undefined) return iadd(ia, ib);
  const ra = tryReal(a), rb = tryReal(b);
  if (ra !== undefined && rb !== undefined) return D(ra + rb);
  if (typeof a === 'string' || typeof b === 'string') return concat2(str(a), str(b));
  throw arithError('+', a, b);
}
function vmul(a, b) {
  if (typeof a === 'number' && typeof b === 'number') {
    if (Number.isInteger(a) && Number.isInteger(b)) { const r = a * b; return (r <= MAXS && r >= -MAXS) ? r + 0 : big2(BigInt(a) * BigInt(b)); }
    return D(a * b);
  }
  const ia = tryInt(a), ib = tryInt(b);
  if (ia !== undefined && ib !== undefined) return imul(ia, ib);
  const ra = tryReal(a), rb = tryReal(b);
  if (ra !== undefined && rb !== undefined) return D(ra * rb);
  throw arithError('*', a, b);
}
function vdiv(a, b) {
  const ia = tryInt(a), ib = tryInt(b);
  if (ia !== undefined && ib !== undefined) return idiv(ia, ib);
  const ra = tryReal(a), rb = tryReal(b);
  if (ra !== undefined && rb !== undefined) return D(ra / rb);
  throw arithError('/', a, b);
}
function vmod(a, b) {
  const ia = tryInt(a), ib = tryInt(b);
  if (ia !== undefined && ib !== undefined) return imod(ia, ib);
  const ra = tryReal(a), rb = tryReal(b);
  if (ra !== undefined && rb !== undefined) return D(ra % rb);
  throw arithError('%', a, b);
}

// Values.Same (equal). 구조체 값끼리 비교는 sameS (구조체가 없는 프로그램의 equal2는 이전과 같은 코드)
// ==를 다시 정의한 구조체 값은 그 결과 (1.6.0)
const sameS = (a, b) => (a instanceof JStruct ? sameStruct(a, b) : same(a, b));
function sameStruct(a, b) {
  const f = a[OP_EQ];
  if (typeof f === 'function') return truthy(callOp(a, f, [b]));
  return b instanceof JStruct && a.$line === b.$line && a.$same(b);
}
function same(a, b) {
  if (typeof a === 'number' && typeof b === 'number') return a === b;
  if (a === b) return a === a || typeof a !== 'number';
  const ia = tryInt(a), ib = tryInt(b);
  if (ia !== undefined && ib !== undefined) return ia == ib; // eslint-disable-line eqeqeq
  const ra = tryReal(a), rb = tryReal(b);
  if (ra !== undefined && rb !== undefined) return ra === rb;
  return false; // object.Equals: 문자열/논리형은 위의 a === b, 컬렉션은 참조 비교
}
// StructInstance.Equals: 같은 struct 줄에서 만들었고(같은 클래스), 필드 이름이 모두 같고, 이름이 같은 필드의 값이 모두 같음 (배열/리스트 필드는 원소끼리)
// Jyuno 1.6.2부터 필드를 만든 순서는 상관없고, 값은 왼쪽 값의 필드 순서대로 비교 (다시 정의한 ==가 불리는 순서)
function sameFields(a, b) {
  const oa = a.$o;
  if (oa !== b.$o) { // 복사본끼리는 순서 배열을 공유하므로 이름이 같음
    const pa = a.fieldProps();
    if (pa.length !== b.fieldProps().length) return false;
    for (const p of pa) { const y = b[p]; if (y === U || isMember(y)) return false; }
  }
  for (const p of oa) {
    const x = a[p];
    if (x === U || isMember(x)) continue;
    if (!fieldSame(x, b[p], a, b)) return false;
  }
  return true;
}
// 지금 비교하고 있는 배열/리스트 쌍 (자기 자신을 담은 리스트는 이미 비교하고 있는 쌍이라면 같다고 봄, Jyuno 1.6.2)
const COMPARING = [];
// oa, ob: x와 y를 담고 있는 구조체 값 (그 구조체 값에 묶인 함수 값은 같은 구조체 함수라면 같음, Jyuno 1.10.0)
function fieldSame(x, y, oa, ob) {
  if (x instanceof JConst) x = x.v;
  if (y instanceof JConst) y = y.v;
  if (typeof x === 'function' || typeof y === 'function') {
    const ba = typeof x === 'function' && x.$self === oa, bb = typeof y === 'function' && y.$self === ob;
    if (ba || bb) return ba && bb && x.$m === y.$m;
  }
  if (x instanceof JList && y instanceof JList) {
    if (x === y) return true;
    if (x.a.length !== y.a.length) return false;
    for (let k = 0; k < COMPARING.length; k += 2) if (COMPARING[k] === x && COMPARING[k + 1] === y) return true;
    COMPARING.push(x, y);
    try {
      for (let i = 0; i < x.a.length; i++) if (!fieldSame(x.a[i], y.a[i], oa, ob)) return false;
      return true;
    } finally { COMPARING.length -= 2; }
  }
  return sameS(x, y);
}

// Values.Compare (less/greater): 음수/0/양수, NaN이 있으면 null
function compare(a, b) {
  if (typeof a === 'number' && typeof b === 'number') {
    if (a !== a || b !== b) return Number.isInteger(a) && Number.isInteger(b) ? 0 : null;
    return a < b ? -1 : a > b ? 1 : 0;
  }
  if (a instanceof JStruct || b instanceof JStruct) { const o = ovOrder(a, b); if (o !== undefined) return o; } // <, >를 다시 정의한 구조체 값
  const ia = tryInt(a), ib = tryInt(b);
  if (ia !== undefined && ib !== undefined) return ia < ib ? -1 : ia > ib ? 1 : 0;
  const ra = tryReal(a), rb = tryReal(b);
  if (ra !== undefined && rb !== undefined) {
    if (ra !== ra || rb !== rb) return null;
    return ra < rb ? -1 : ra > rb ? 1 : 0;
  }
  if (typeof a === 'string' && typeof b === 'string') return a < b ? -1 : a > b ? 1 : 0;
  if (typeof a === 'boolean' && typeof b === 'boolean') return a === b ? 0 : a ? 1 : -1;
  throw err(`'${show(a)}'와/과 '${show(b)}'은/는 크기를 비교할수 없습니다.`);
}

// ───────────── 컬렉션 (Collections.cs) ─────────────
function elemOf(v) {
  if (typeof v === 'number') return Number.isInteger(v) ? 'long' : 'double';
  if (typeof v === 'string') return 'string';
  if (typeof v === 'boolean') return 'bool';
  if (v instanceof JDouble) return 'double';
  if (typeof v === 'bigint') return 'long';
  return 'other';
}
function infer(items) {
  if (items.length === 0 || items[0] === null) return 'object';
  const t = elemOf(items[0]);
  if (t === 'other') return 'object';
  for (let i = 1; i < items.length; i++) if (items[i] === null || elemOf(items[i]) !== t) return 'object';
  return t;
}
const newArray = (items) => new JList(infer(items), true, items);
const newList = (items) => new JList(infer(items), false, items);

const NOFIT = Symbol('nofit');
function fit(v, e) {
  if (e === 'object') return v;
  if (v === null) return e === 'string' ? null : NOFIT;
  switch (e) {
    case 'long': return isInt(v) ? v : NOFIT;
    case 'double':
      if (typeof v === 'number') return Number.isInteger(v) ? new JDouble(v) : v;
      if (v instanceof JDouble) return v;
      if (typeof v === 'bigint') return D(Number(v));
      return NOFIT;
    case 'string': return typeof v === 'string' ? v : NOFIT;
    case 'bool': return typeof v === 'boolean' ? v : NOFIT;
  }
  return NOFIT;
}
function createLike(origin, items) {
  const out = new Array(items.length);
  for (let i = 0; i < items.length; i++) {
    const f = fit(items[i], origin.e);
    if (f === NOFIT) return origin.fixed ? newArray(items) : newList(items);
    out[i] = f;
  }
  return new JList(origin.e, origin.fixed, out);
}
function colAdd(first, args, start) {
  let total = first.a.length;
  for (let i = start; i < args.length; i++) total += args[i] instanceof JList ? args[i].a.length : 1;
  memReserve(16 * total);
  const items = first.a.slice();
  for (let i = start; i < args.length; i++) {
    const v = args[i];
    if (v instanceof JList) { for (const x of v.a) items.push(x); } else items.push(own(v)); // 구조체 값은 복사본을 담음
  }
  return createLike(first, items);
}
// 구조체 값이 있을 때 HashSet<object>(SameComparer)에서 값 찾기: 해시가 같은 값(구조체는 같은 struct 줄)만, 최근에 넣은 값부터 비교
// (==를 다시 정의한 구조체 값은 넣어둔 값의 함수가 실행되므로 호출 순서와 횟수가 C#과 같아야 함)
const sameHash = (x, y) => (x instanceof JStruct ? y instanceof JStruct && x.$line === y.$line : !(y instanceof JStruct));
function setFind(set, v) {
  for (let i = set.length - 1; i >= 0; i--) { const s = set[i]; if (sameHash(s, v) && sameS(s, v)) return true; }
  return false;
}
// SameComparer와 같은 기준의 키 (NaN은 어떤 값과도 같지 않음)
function sameKey(v) {
  if (v === null) return 'z';
  if (typeof v === 'number') return v !== v ? null : 'n' + v;
  if (v instanceof JDouble) return 'n' + (v.v === 0 ? 0 : Number.isSafeInteger(v.v) ? v.v : BigInt(v.v).toString());
  if (typeof v === 'bigint') return 'n' + v.toString();
  if (typeof v === 'string') return 's' + v;
  if (typeof v === 'boolean') return 'b' + v;
  return v; // 컬렉션은 참조
}
function colSub(first, remove) {
  const all = remove instanceof JList ? remove.a : [remove];
  if (all.some((x) => x instanceof JStruct)) { // 구조체 값은 필드끼리 비교 (C#의 HashSet처럼 차례대로)
    const set = [];
    for (const y of all) if (!setFind(set, y)) set.push(y);
    const items = [];
    for (const x of first.a) if (!setFind(set, x)) items.push(x);
    return createLike(first, items);
  }
  const set = new Set();
  const add = (x) => { const k = sameKey(x); if (k !== null) set.add(k); };
  if (remove instanceof JList) remove.a.forEach(add); else add(remove);
  const items = [];
  for (const x of first.a) { const k = sameKey(x); if (k === null || !set.has(k)) items.push(x); }
  return createLike(first, items);
}
function indexOf(list, index) {
  const i = tryInt(index);
  if (i === undefined) throw err(`인덱스는 정수여야 합니다. ('${show(index)}')`);
  if (i < 0 || i >= list.a.length) throw err(`인덱스 ${i}은/는 범위를 벗어났습니다. (길이: ${list.a.length})`);
  return Number(i);
}
function listGet(list, index) {
  if (typeof index === 'number' && index >= 0 && index < list.a.length && Number.isInteger(index)) return list.a[index];
  return list.a[indexOf(list, index)];
}
function listSet(list, index, value) {
  const i = indexOf(list, index);
  const f = fit(value, list.e);
  if (f === NOFIT) throw err(`'${show(value)}'은/는 이 컬렉션의 원소 타입(${ELEM_NAME[list.e]})에 넣을수 없습니다.`);
  list.a[i] = own(f);
  return null;
}
// for 문의 순회 대상 (시작할 때 복사)
function forItems(v) {
  if (typeof v === 'string') { memReserve(40 * v.length); memAlloc(40 * v.length); const r = new Array(v.length); for (let i = 0; i < v.length; i++) r[i] = v[i]; return r; }
  if (v instanceof JList) { memReserve(8 * v.a.length); memAlloc(8 * v.a.length); return v.a.slice(); }
  throw err(`'${show(v)}'은/는 순회할수 없습니다. (배열/리스트/문자열만 가능)`);
}
// repeat 횟수 (자연수가 아니면 0)
function repeatCount(args) {
  if (args.length === 0) return 0;
  const n = tryInt(args[0]);
  return n !== undefined && n > 0 ? Number(n) : 0;
}

// ───────────── 숫자 변환 (Values.ToInteger / ToReal) ─────────────
const INT_RE = /^[\t\n\v\f\r ]*([+-]?[0-9]+)[\t\n\v\f\r ]*$/;
function toInteger(v) {
  const i = tryInt(v);
  if (i !== undefined) return i;
  const r = tryReal(v);
  if (r !== undefined) {
    const t = Math.trunc(r);
    if (t >= -9223372036854775808 && t < 9223372036854775808) return big2(BigInt(t));
    return null;
  }
  if (typeof v === 'boolean') return v ? 1 : 0;
  const m = INT_RE.exec(str(v));
  if (!m) return null;
  const b = BigInt(m[1]);
  return b > 9223372036854775807n || b < LONG_MIN ? null : big2(b);
}
const REAL_RE = /^[\t\n\v\f\r ]*([+-]?)((?:[0-9][0-9,]*)?(?:\.[0-9]*)?)(?:[eE]([+-]?[0-9]+))?[\t\n\v\f\r ]*$/;
function toReal(v) {
  const r = tryReal(v);
  if (r !== undefined) return D(r);
  if (typeof v === 'boolean') return D(v ? 1 : 0);
  const s = str(v);
  const m = REAL_RE.exec(s);
  if (m && /[0-9]/.test(m[2]) && !m[2].startsWith(',')) return D(parseFloat(m[1] + m[2].replace(/,/g, '') + (m[3] !== undefined ? 'e' + m[3] : '')));
  const t = s.trim().toLowerCase();
  if (t === 'nan' || t === '+nan' || t === '-nan') return NaN;
  if (t === 'infinity' || t === '+infinity' || t === '∞') return Infinity;
  if (t === '-infinity' || t === '-∞') return -Infinity;
  return null;
}

// ───────────── 내장 함수 (JyunoCommands.AddDefault) ─────────────
// 인자 배열을 받는 일반형: 이름이 다시 정의될수 있는 자리나 인자 개수가 많은 호출에서 사용
const builtins = {
  int(args) { if (args.length === 0) return 0; if (args.length === 1) { if (args[0] === null) throw nullError(); return toInteger(args[0]); } return null; },
  double(args) { if (args.length === 0) return new JDouble(0); if (args.length === 1) { if (args[0] === null) throw nullError(); return toReal(args[0]); } return null; },
  string(args) { if (args.length === 0) return ''; if (args[0] === null) throw nullError(); return str(args[0]); },
  array(args) { return newArray(args.map(own)); },
  list(args) { return newList(args.map(own)); },
  length(args) {
    if (args.length === 0) throw err('길이를 구할 값이 필요합니다.');
    return length1(args[0]);
  },
  add(args) {
    if (args.length === 0) throw err('덧셈을 할 값들을 넣지 않았습니다.');
    const o = overloaded(args, '+', builtins.add);
    if (o !== NOOV) return o;
    if (args[0] instanceof JList) return colAdd(args[0], args, 1);
    if (args.length === 1) return args[0];
    for (const a of args) if (typeof a === 'string') { let s = ''; for (const x of args) s = concat2(s, str(x)); return s; }
    let sum = args[0];
    for (let i = 1; i < args.length; i++) sum = vadd(sum, args[i]);
    return sum;
  },
  sub(args) {
    if (args.length < 2) throw err('뺄셈 할 값 2개가 필요합니다.');
    return sub2(args[0], args[1]);
  },
  mul(args) {
    if (args.length === 0) return 1;
    const o = overloaded(args, '*', builtins.mul);
    if (o !== NOOV) return o;
    if (typeof args[0] === 'string') {
      if (args.length === 1) return args[0];
      return repeatString(args[0], args[1]);
    }
    let m = 1;
    for (const a of args) { if (a === null) throw nullError(); m = vmul(m, a); }
    return m;
  },
  div(args) { if (args.length < 2) throw err('나눗셈 할 값 2개가 필요합니다.'); return div2(args[0], args[1]); },
  mod(args) { if (args.length < 2) throw err('모듈로 연산 할 값 2개가 필요합니다.'); return mod2(args[0], args[1]); },
  equal(args) {
    if (args.length < 2) throw err('비교할 대상이 최소 2개 이상 있어야 합니다.');
    for (let i = 1; i < args.length; i++) if (!sameS(args[i - 1], args[i])) return false;
    return true;
  },
  less(args) { return ordered(args, 'less', -1); },
  greater(args) { return ordered(args, 'greater', 1); },
  and(args) {
    if (args.length === 0) throw err('and 연산을 할 값이 필요합니다.');
    const o = overloaded(args, '&', builtins.and);
    if (o !== NOOV) return o;
    const b = bitwise(args, 'and');
    if (b !== undefined) return b;
    for (const a of args) if (!truthy(a)) return false;
    return true;
  },
  or(args) {
    if (args.length === 0) throw err('or 연산을 할 값이 필요합니다.');
    const o = overloaded(args, '|', builtins.or);
    if (o !== NOOV) return o;
    const b = bitwise(args, 'or');
    if (b !== undefined) return b;
    for (const a of args) if (truthy(a)) return true;
    return false;
  },
  not(args) { if (args.length === 0) throw err('not 연산을 할 값이 필요합니다.'); return not1(args[0]); },
  bool(args) { return args.length > 0 && truthy(args[0]); },
};

function ordered(args, name, sign) {
  if (args.length === 0) throw err(`${name} 비교를 할 값이 필요합니다.`);
  let result = true;
  for (let i = 1; i < args.length; i++) {
    const a = args[i - 1], b = args[i];
    if (a instanceof JStruct || b instanceof JStruct) { // <, >를 다시 정의한 구조체 값
      const r = sign < 0 ? ovLess(a, b) : ovGreater(a, b);
      if (r !== undefined) { if (!r) result = false; continue; }
    }
    const o = compare(a, b);
    if (o === null || (sign < 0 ? !(o < 0) : !(o > 0))) result = false;
  }
  return result;
}
function bitwise(args, op) {
  let r;
  for (let i = 0; i < args.length; i++) {
    const v = tryInt(args[i]);
    if (v === undefined) return undefined;
    if (i === 0) { r = v; continue; }
    if (typeof r === 'number' && typeof v === 'number' && r === (r | 0) && v === (v | 0)) r = op === 'and' ? (r & v) : (r | v);
    else r = big2(op === 'and' ? (BigInt(r) & BigInt(v)) : (BigInt(r) | BigInt(v)));
  }
  return r;
}
function repeatString(s, count) {
  if (count === null) throw nullError();
  const n = tryInt(count);
  if (n === undefined) throw err('문자열을 반복할 횟수는 정수여야 합니다.');
  if (n <= 0 || s.length === 0) return '';
  if (n > Math.floor(STRING_MAX / s.length)) throw err('반복한 문자열이 너무 깁니다. (최대 536,870,912자)');
  const bytes = 2 * s.length * Number(n);
  memReserve(bytes);
  memAlloc(bytes);
  return memHold(s.repeat(Number(n)), bytes);
}

// ───────────── 인자 개수가 정해진 빠른 경로 (이름이 내장 함수로 고정된 호출 자리에서 사용) ─────────────
function add2(a, b) {
  if (typeof a === 'number' && typeof b === 'number') {
    if (Number.isInteger(a) && Number.isInteger(b)) { const r = a + b; return (r <= MAXS && r >= -MAXS) ? r : big2(BigInt(a) + BigInt(b)); }
    return D(a + b);
  }
  if (a instanceof JStruct) { const f = opFn(a, '+'); if (f !== undefined) return callOp(a, f, [b]); }
  if (typeof a === 'string') return concat2(a, typeof b === 'string' ? b : str(b));
  if (a instanceof JList) return colAdd(a, [a, b], 1);
  if (typeof b === 'string') return concat2(str(a), b);
  return vadd(a, b);
}
// 문자열 이어붙이기: 만든 양을 셈 (V8은 이어붙인 문자열을 나중에 펼치므로 결과 길이만큼으로 어림)
function concat2(a, b) {
  const n = a.length + b.length;
  if (n > STRING_MAX) throw err(`문자열이 너무 깁니다. (${n}자, 최대 536,870,912자)`);
  memAlloc(2 * n);
  return n >= MEM_HOLD ? memHold(a + b, 2 * n) : a + b;
}
function sub2(a, b) {
  if (typeof a === 'number' && typeof b === 'number') {
    if (Number.isInteger(a) && Number.isInteger(b)) { const r = a - b; return (r <= MAXS && r >= -MAXS) ? r : big2(BigInt(a) - BigInt(b)); }
    return D(a - b);
  }
  if (a instanceof JStruct) { const f = opFn(a, '-'); if (f !== undefined) return callOp(a, f, [b]); }
  if (a instanceof JList) return colSub(a, b);
  if (typeof a === 'string') {
    if (b === null) throw nullError();
    if (typeof b !== 'string') throw err(`문자열에서 뺄 값은 문자열이어야 합니다. ('${show(b)}')`);
    return b === '' ? a : a.split(b).join('');
  }
  const ia = tryInt(a), ib = tryInt(b);
  if (ia !== undefined && ib !== undefined) return isub(ia, ib);
  const ra = tryReal(a), rb = tryReal(b);
  if (ra !== undefined && rb !== undefined) return D(ra - rb);
  throw err('숫자 또는 문자열 이외에는 뺄셈 연산을 할수 없습니다.');
}
function mul2(a, b) {
  if (typeof a === 'number' && typeof b === 'number') {
    if (Number.isInteger(a) && Number.isInteger(b)) { const r = a * b; return (r <= MAXS && r >= -MAXS) ? r + 0 : big2(BigInt(a) * BigInt(b)); }
    return D(a * b);
  }
  return builtins.mul([a, b]);
}
function div2(a, b) {
  if (typeof a === 'number' && typeof b === 'number') {
    if (Number.isInteger(b)) {
      if (b === 0) throw err('0으로 나눌수 없습니다.');
      if (Number.isInteger(a)) return (a - a % b) / b + 0;
    }
    return D(a / b);
  }
  if (a instanceof JStruct) { const f = opFn(a, '/'); if (f !== undefined) return callOp(a, f, [b]); }
  if (typeof a === 'string') {
    if (b === null) throw nullError();
    const sep = str(b);
    return new JList('string', true, sep === '' ? [a] : a.split(sep));
  }
  if (b === null) throw nullError();
  if (tryInt(b) == 0 && isInt(b)) throw err('0으로 나눌수 없습니다.'); // eslint-disable-line eqeqeq
  if (a === null) throw nullError();
  return vdiv(a, b);
}
function mod2(a, b) {
  if (typeof a === 'number' && typeof b === 'number') {
    if (Number.isInteger(b)) {
      if (b === 0) throw err('0으로 나눌수 없습니다.');
      if (Number.isInteger(a)) return (a % b) + 0;
    }
    return D(a % b);
  }
  if (a instanceof JStruct) { const f = opFn(a, '%'); if (f !== undefined) return callOp(a, f, [b]); }
  if (b === null) throw nullError();
  if (tryInt(b) == 0 && isInt(b)) throw err('0으로 나눌수 없습니다.'); // eslint-disable-line eqeqeq
  if (a === null) throw nullError();
  return vmod(a, b);
}
const equal2 = (a, b) => (typeof a === 'number' && typeof b === 'number' ? a === b : same(a, b));
const equalS2 = (a, b) => (typeof a === 'number' && typeof b === 'number' ? a === b : sameS(a, b)); // 구조체가 있는 프로그램
function less2(a, b) {
  if (typeof a === 'number' && typeof b === 'number') return a < b;
  if (a instanceof JStruct || b instanceof JStruct) { const r = ovLess(a, b); if (r !== undefined) return r; }
  const o = compare(a, b);
  return o !== null && o < 0;
}
function greater2(a, b) {
  if (typeof a === 'number' && typeof b === 'number') return a > b;
  if (a instanceof JStruct || b instanceof JStruct) { const r = ovGreater(a, b); if (r !== undefined) return r; }
  const o = compare(a, b);
  return o !== null && o > 0;
}
function and2(a, b) {
  if (typeof a === 'number' && typeof b === 'number' && a === (a | 0) && b === (b | 0)) return a & b;
  return builtins.and([a, b]);
}
function or2(a, b) {
  if (typeof a === 'number' && typeof b === 'number' && a === (a | 0) && b === (b | 0)) return a | b;
  return builtins.or([a, b]);
}
function not1(a) {
  if (typeof a === 'number' && Number.isInteger(a)) { const r = -a - 1; return r >= -MAXS ? r : big2(~BigInt(a)); }
  if (typeof a === 'bigint') return big2(~a);
  if (a instanceof JStruct) { const f = opFn(a, '!'); if (f !== undefined) return callOp(a, f, []); }
  return !truthy(a);
}
function length1(v) {
  if (typeof v === 'string') return v.length;
  if (v instanceof JList) return v.a.length;
  if (v === null) throw nullError();
  throw err(`'${str(v)}'은/는 문자열 또는 배열/리스트가 아니므로 길이를 구할수 없습니다.`);
}

// ───────────── 연산자 (Jyuno 1.6.0, OperatorCompiler.cs의 binary/unary) ─────────────
// +, -, *, /, %, &, |는 같은 계산을 하는 내장 함수의 빠른 경로(add2 등)를 그대로 사용
// 다시 정의한 연산자는 왼쪽 값의 구조체 함수를 오른쪽 값을 인자로 호출하고, 결과를 그대로 돌려줌 (비교 연산자도 bool로 바꾸지 않음)
// 다시 정의하지 않은 비교 연산자는 다른 비교 연산자에서 이끌어냄 (Overloads.cs, 이때는 bool)
function opEq(a, b) { // 구조체가 있는 프로그램의 == (없다면 equal2)
  if (typeof a === 'number' && typeof b === 'number') return a === b;
  if (a instanceof JStruct) {
    const f = a[OP_EQ];
    if (typeof f === 'function') return callOp(a, f, [b]);
    return b instanceof JStruct && a.$line === b.$line && a.$same(b);
  }
  return same(a, b);
}
function opNe(a, b) {
  if (typeof a === 'number' && typeof b === 'number') return a !== b;
  if (a instanceof JStruct) {
    const f = a[OP_NE];
    if (typeof f === 'function') return callOp(a, f, [b]);
    const e = a[OP_EQ];
    if (typeof e === 'function') return !truthy(callOp(a, e, [b]));
    return !(b instanceof JStruct && a.$line === b.$line && a.$same(b));
  }
  return !same(a, b);
}
function opLt(a, b) {
  if (typeof a === 'number' && typeof b === 'number') return a < b;
  if (a instanceof JStruct || b instanceof JStruct) {
    const f = opFn(a, '<'); if (f !== undefined) return callOp(a, f, [b]);
    const r = ov(b, '>', a); if (r !== NOOV) return truthy(r);
  }
  const o = compare(a, b);
  return o !== null && o < 0;
}
function opGt(a, b) {
  if (typeof a === 'number' && typeof b === 'number') return a > b;
  if (a instanceof JStruct || b instanceof JStruct) {
    const f = opFn(a, '>'); if (f !== undefined) return callOp(a, f, [b]);
    const r = ov(b, '<', a); if (r !== NOOV) return truthy(r);
  }
  const o = compare(a, b);
  return o !== null && o > 0;
}
function opLe(a, b) {
  if (typeof a === 'number' && typeof b === 'number') return a <= b;
  if (a instanceof JStruct || b instanceof JStruct) {
    const f = opFn(a, '<='); if (f !== undefined) return callOp(a, f, [b]);
    const g = ovGreater(a, b); if (g !== undefined) return !g;
  }
  const o = compare(a, b);
  return o !== null && o <= 0;
}
function opGe(a, b) {
  if (typeof a === 'number' && typeof b === 'number') return a >= b;
  if (a instanceof JStruct || b instanceof JStruct) {
    const f = opFn(a, '>='); if (f !== undefined) return callOp(a, f, [b]);
    const l = ovLess(a, b); if (l !== undefined) return !l;
  }
  const o = compare(a, b);
  return o !== null && o >= 0;
}
// ^: 정수끼리는 비트 XOR, 그 외에는 참/거짓이 다른지
function opXor(a, b) {
  if (typeof a === 'number' && typeof b === 'number' && a === (a | 0) && b === (b | 0)) return a ^ b;
  if (a instanceof JStruct) { const f = opFn(a, '^'); if (f !== undefined) return callOp(a, f, [b]); }
  const x = tryInt(a), y = tryInt(b);
  if (x !== undefined && y !== undefined) return big2(BigInt(x) ^ BigInt(y));
  return truthy(a) !== truthy(b);
}
// <<, >>: 정수끼리만 (C#의 long처럼 이동 횟수는 하위 6비트, >>는 부호를 유지)
function opShift(a, b, left) {
  const sym = left ? '<<' : '>>';
  if (a instanceof JStruct) { const f = opFn(a, sym); if (f !== undefined) return callOp(a, f, [b]); }
  const x = tryInt(a), y = tryInt(b);
  if (x === undefined || y === undefined) throw err(`'${sym}' 연산은 정수끼리만 할수 있습니다. ('${show(a)}' ${sym} '${show(b)}')`);
  const n = typeof y === 'number' ? (y & 63) : Number(y & 63n);
  if (left) {
    if (typeof x === 'number') { const r = x * 2 ** n; if (r <= MAXS && r >= -MAXS) return r + 0; }
    return big2(BigInt(x) << BigInt(n));
  }
  if (typeof x === 'number') return Math.floor(x / 2 ** n) + 0;
  return big2(BigInt(x) >> BigInt(n));
}
const opShl = (a, b) => opShift(a, b, true);
const opShr = (a, b) => opShift(a, b, false);
// 단항 연산자
function opNeg(a) {
  if (typeof a === 'number') return a === 0 ? 0 : -a; // 정수 0은 -0이 아닌 0
  if (typeof a === 'bigint') return big2(-a);
  if (a instanceof JDouble) return new JDouble(-a.v);
  if (a instanceof JStruct) { const f = opFn(a, '-'); if (f !== undefined) return callOp(a, f, []); }
  throw err(`'-' 연산은 숫자에만 할수 있습니다. ('${show(a)}')`);
}
function opPlus(a) {
  if (typeof a === 'number' || typeof a === 'bigint' || a instanceof JDouble) return a;
  if (a instanceof JStruct) { const f = opFn(a, '+'); if (f !== undefined) return callOp(a, f, []); }
  throw err(`'+' 연산은 숫자에만 할수 있습니다. ('${show(a)}')`);
}
function opNot(a) {
  if (a === true) return false;
  if (a === false) return true;
  if (a instanceof JStruct) { const f = opFn(a, '!'); if (f !== undefined) return callOp(a, f, []); }
  return !truthy(a);
}
function opCom(a) {
  if (typeof a === 'number' && Number.isInteger(a)) { const r = -a - 1; return r >= -MAXS ? r : big2(~BigInt(a)); }
  if (typeof a === 'bigint') return big2(~a);
  if (a instanceof JStruct) { const f = opFn(a, '~'); if (f !== undefined) return callOp(a, f, []); }
  throw err(`'~' 연산은 정수에만 할수 있습니다. ('${show(a)}')`);
}

// ───────────── 수학 (JyunoCommands.AddMath) ─────────────
function realArg(v) {
  if (v === null) throw nullError();
  const r = tryReal(v);
  if (r === undefined) throw err(`'${str(v)}'은/는 숫자가 아닙니다.`);
  return r;
}
function netLog(a, b) {
  if (a !== a) return a;
  if (b !== b) return b;
  if (b === 1) return NaN;
  if (a !== 1 && (b === 0 || b === Infinity)) return NaN;
  return Math.log(a) / Math.log(b);
}
const mathFunctions = {
  'math.sin': (a) => { if (!a.length) throw err('사인 값을 구할 인자가 필요합니다.'); return D(Math.sin(realArg(a[0]))); },
  'math.cos': (a) => { if (!a.length) throw err('코사인 값을 구할 인자가 필요합니다.'); return D(Math.cos(realArg(a[0]))); },
  'math.tan': (a) => { if (!a.length) throw err('탄젠트 값을 구할 인자가 필요합니다.'); return D(Math.tan(realArg(a[0]))); },
  'math.pow': (a) => { if (a.length < 2) throw err('거듭제곱에 필요한 밑과 지수가 누락되었습니다.'); return D(Math.pow(realArg(a[0]), realArg(a[1]))); },
  'math.log': (a) => {
    if (a.length < 1) throw err('로그에 필요한 진수가 누락되었습니다.');
    if (a.length === 1) return D(Math.log10(realArg(a[0])));
    return D(netLog(realArg(a[0]), realArg(a[1])));
  },
  'math.log2': (a) => { if (a.length < 1) throw err('로그에 필요한 진수가 누락되었습니다.'); return D(Math.log2(realArg(a[0]))); },
  'math.abs': (a) => {
    if (!a.length) throw err('절댓값을 구할 값이 필요합니다.');
    const v = a[0];
    if (v === null) throw nullError();
    if (typeof v === 'number') return Number.isInteger(v) ? Math.abs(v) : Math.abs(v);
    if (v instanceof JDouble) return new JDouble(Math.abs(v.v));
    if (typeof v === 'bigint') {
      if (v === LONG_MIN) throw err(`'${show(v)}'의 절댓값은 정수의 범위를 벗어납니다.`);
      return big2(v < 0n ? -v : v);
    }
    throw err(`'${show(v)}'은/는 숫자가 아니므로 절댓값을 구할수 없습니다.`);
  },
};
const mathConstants = { 'math.pi': Math.PI, 'math.nan': NaN, 'math.tau': 2 * Math.PI };

// ───────────── 난수 (math.random, math.csprng, Jyuno 1.4.1) ─────────────
// 인자 규칙: (없음) → [0, 1) 실수, max → [0, max), min max → [min, max) (둘다 정수면 정수, 아니면 실수)
const TWO64 = 1n << 64n;
let cryptoSource;
function secureBytes(n) {
  if (cryptoSource === undefined) {
    cryptoSource = null;
    if (typeof globalThis !== 'undefined' && globalThis.crypto && typeof globalThis.crypto.getRandomValues === 'function') cryptoSource = globalThis.crypto;
    else if (typeof require === 'function') { try { cryptoSource = require('crypto').webcrypto; } catch (e) { cryptoSource = null; } }
  }
  if (!cryptoSource) throw err('math.csprng: 이 환경에서는 암호학적으로 안전한 난수 생성기(crypto.getRandomValues)를 쓸수 없습니다.');
  return cryptoSource.getRandomValues(new Uint32Array(n));
}
const fastSource = {
  real: () => Math.random(),
  bits64: () => (BigInt(Math.floor(Math.random() * 4294967296)) << 32n) | BigInt(Math.floor(Math.random() * 4294967296)),
};
const secureSource = {
  // 상위 53비트로 [0, 1) 실수
  real: () => { const w = secureBytes(2); return ((w[0] >>> 5) * 67108864 + (w[1] >>> 6)) / 9007199254740992; },
  bits64: () => { const w = secureBytes(2); return (BigInt(w[0]) << 32n) | BigInt(w[1]); },
};
function randomFunction(name, source) {
  const realArgOf = (v) => {
    if (v === null) throw nullError();
    const r = tryReal(v);
    if (r === undefined) throw err(`${name}: '${show(v)}'은/는 숫자가 아닙니다.`);
    return r;
  };
  const integer = (min, max) => {
    if (min >= max) throw err(`${name}: 범위가 비어있습니다. (최솟값 ${min}이/가 최댓값 ${max}보다 작아야 합니다)`);
    if (source === fastSource && typeof min === 'number' && typeof max === 'number' && max - min <= MAXS) return min + Math.floor(Math.random() * (max - min));
    const range = BigInt(max) - BigInt(min);
    // 2^64를 range로 나눈 나머지보다 작은 값을 버려서 치우침 없이 뽑음 (Jyuno와 같은 방법)
    const threshold = (TWO64 - range) % range;
    for (;;) {
      const bits = source.bits64();
      if (bits >= threshold) return big2(BigInt(min) + bits % range);
    }
  };
  const real = (min, max) => {
    if (!isFinite(min) || !isFinite(max)) throw err(`${name}: 범위는 유한한 숫자여야 합니다.`);
    if (min >= max) throw err(`${name}: 범위가 비어있습니다. (최솟값 ${fmtDouble(min)}이/가 최댓값 ${fmtDouble(max)}보다 작아야 합니다)`);
    for (;;) {
      const u = source.real();
      const r = (1 - u) * min + u * max;
      if (r >= min && r < max) return D(r);
    }
  };
  return (args) => {
    if (args.length === 0) return D(source.real());
    if (args.length === 1) {
      const max = tryInt(args[0]);
      return max !== undefined ? integer(0, max) : real(0, realArgOf(args[0]));
    }
    const min = tryInt(args[0]), max = tryInt(args[1]);
    if (min !== undefined && max !== undefined) return integer(min, max);
    return real(realArgOf(args[0]), realArgOf(args[1]));
  };
}
mathFunctions['math.random'] = randomFunction('math.random', fastSource);
mathFunctions['math.csprng'] = randomFunction('math.csprng', secureSource);

// ───────────── 컬렉션 함수 (array.*, list.*, Jyuno 1.4.1~1.4.2의 Collections.cs) ─────────────
const MAX_LENGTH = 2147483591; // C#의 Array.MaxLength
function colTarget(args, name) {
  if (args.length === 0) throw err(`${name}: 배열/리스트가 필요합니다.`);
  const v = args[0];
  if (v instanceof JList) return v;
  if (v === null) throw nullError();
  throw err(`${name}: '${show(v)}'은/는 배열/리스트가 아닙니다.`);
}
function resizable(list, name) {
  if (list.fixed) throw err(`${name}: 길이를 바꿀수 없는 컬렉션(배열 등)입니다. list로 만든 리스트를 사용하세요.`);
}
// 정수 인자 (min ~ max)
function intArg(v, what, min, max, name) {
  const i = tryInt(v);
  if (i === undefined) throw err(`${name}: ${what}은/는 정수여야 합니다. ('${show(v)}')`);
  if (i < min || i > max) throw err(`${name}: ${what} ${i}은/는 범위(${min} ~ ${max})를 벗어났습니다.`);
  return Number(i);
}
function fitOrThrow(list, v, name) {
  const f = fit(v, list.e);
  if (f === NOFIT) throw err(`${name}: '${show(v)}'은/는 이 컬렉션의 원소 타입(${ELEM_NAME[list.e]})에 넣을수 없습니다.`);
  return f;
}
// sort의 비교: less/greater와 같은 기준, NaN은 가장 앞
function sortCompare(a, b) {
  const o = compare(a, b);
  if (o !== null) return o;
  const ra = tryReal(a), rb = tryReal(b);
  const na = ra !== undefined && ra !== ra, nb = rb !== undefined && rb !== rb;
  return na === nb ? 0 : na ? -1 : 1;
}
// 비교 함수로 a가 b보다 앞에 와야 하는지 (Jyuno 1.10.0): 앞이면 음수(같으면 0, 뒤면 양수) 또는 true
function precedes(fn, a, b, name) {
  const r = fn(a, b);
  if (r === true || r === false) return r;
  const o = tryReal(r);
  if (o !== undefined && o === o) return o < 0;
  throw err(`${name}: 비교 함수는 숫자(앞이면 음수, 같으면 0, 뒤면 양수) 또는 true/false(앞이면 true)를 돌려줘야 합니다. ('${show(r)}')`);
}
// 비교 함수로 하는 안정 정렬 (before(a, b): a가 b보다 앞에 와야 하는지, Jyuno의 merge_sort_by)
function mergeSortBy(items, buffer, start, end, before) {
  if (end - start < 2) return;
  const middle = (start + end) >> 1;
  mergeSortBy(items, buffer, start, middle, before);
  mergeSortBy(items, buffer, middle, end, before);
  if (!before(items[middle], items[middle - 1])) return;
  for (let i = start; i < end; i++) buffer[i] = items[i];
  let left = start, right = middle, at = start;
  while (left < middle && right < end) items[at++] = before(buffer[right], buffer[left]) ? buffer[right++] : buffer[left++];
  while (left < middle) items[at++] = buffer[left++];
  while (right < end) items[at++] = buffer[right++];
}
// 정렬한 원소를 되돌려 넣음 (비교 함수나 연산자 함수가 도중에 길이를 바꿨다면 오류, Jyuno 1.10.0)
function writeBack(list, items) {
  if (list.a.length !== items.length) throw err('정렬하는 동안 배열/리스트의 길이가 바뀌었습니다.');
  for (let i = 0; i < items.length; i++) list.a[i] = items[i];
}
// 함수 값 인자 (array.map, array.filter의 두번째 인자)
function functionArg(args, i, name) {
  if (args.length <= i) throw err(`${name}: 함수가 필요합니다.`);
  const f = args[i];
  if (typeof f !== 'function') throw err(`${name}: '${show(f)}'은/는 함수가 아닙니다. (함수 이름을 인자로 넘기세요)`);
  return f;
}
// 안정 정렬 (Jyuno와 같은 병합 정렬: 비교 순서가 같아야 비교할수 없는 값의 오류 메시지도 같음)
function mergeSort(items, buffer, start, end, sign) {
  if (end - start < 2) return;
  const middle = (start + end) >> 1;
  mergeSort(items, buffer, start, middle, sign);
  mergeSort(items, buffer, middle, end, sign);
  if (sign * sortCompare(items[middle - 1], items[middle]) <= 0) return;
  for (let i = start; i < end; i++) buffer[i] = items[i];
  let left = start, right = middle, at = start;
  while (left < middle && right < end) items[at++] = sign * sortCompare(buffer[right], buffer[left]) < 0 ? buffer[right++] : buffer[left++];
  while (left < middle) items[at++] = buffer[left++];
  while (right < end) items[at++] = buffer[right++];
}
function colIndexOf(args, name) {
  const list = colTarget(args, name);
  if (args.length < 2) throw err(`${name}: 찾을 값이 필요합니다.`);
  const a = list.a;
  for (let i = 0; i < a.length; i++) if (sameS(a[i], args[1])) return i;
  return -1;
}
function colRange(args, array, name) {
  if (args.length === 0) throw err(`${name}: 범위가 필요합니다.`);
  const integer = (i, what) => {
    const v = tryInt(args[i]);
    if (v === undefined) throw err(`${name}: ${what}은/는 정수여야 합니다. ('${show(args[i])}')`);
    return BigInt(v);
  };
  let start = 0n, end, step = 1n;
  if (args.length === 1) end = integer(0, '끝');
  else {
    start = integer(0, '시작');
    end = integer(1, '끝');
    if (args.length > 2) step = integer(2, '간격');
  }
  if (step === 0n) throw err(`${name}: 간격은 0이 될수 없습니다.`);
  let count = 0n;
  if (step > 0n && start < end) count = (end - start - 1n) / step + 1n;
  else if (step < 0n && start > end) count = (start - end - 1n) / -step + 1n;
  if (count > BigInt(MAX_LENGTH)) throw err(`${name}: 원소가 너무 많습니다. (${count}개)`);
  memReserve(8 * Number(count));
  const n = Number(count), items = new Array(n);
  const last = start + (count - 1n) * step;
  if (n > 0 && start >= -BMAX && start <= BMAX && last >= -BMAX && last <= BMAX) {
    const s = Number(start), d = Number(step);
    for (let i = 0; i < n; i++) items[i] = s + i * d;
  } else {
    for (let i = 0; i < n; i++) items[i] = big2(start + BigInt(i) * step);
  }
  return new JList('long', array, items);
}
function addCollectionBuiltins() {
  for (const kind of ['array', 'list']) {
    const array = kind === 'array';
    const f = (n, fn) => { const name = `${kind}.${n}`; builtins[name] = (args) => fn(args, name); };
    f('sort', (args, name) => {
      const list = colTarget(args, name);
      const items = list.a.slice();
      if (args.length > 1 && typeof args[1] === 'function') {
        // 비교 함수 (Jyuno 1.10.0, 세번째 인자가 참이라면 내림차순)
        const cmp = args[1];
        const before = args.length > 2 && truthy(args[2]) ? (a, b) => precedes(cmp, b, a, name) : (a, b) => precedes(cmp, a, b, name);
        mergeSortBy(items, new Array(items.length), 0, items.length, before);
      } else {
        const sign = args.length > 1 && truthy(args[1]) ? -1 : 1;
        mergeSort(items, new Array(items.length), 0, items.length, sign);
      }
      writeBack(list, items);
      return list;
    });
    // 원소마다 함수를 호출한 결과로 새 배열/리스트 (첫 인자와 같은 종류, 원소 타입은 결과로 정함, Jyuno 1.10.0)
    f('map', (args, name) => {
      const list = colTarget(args, name);
      const fn = functionArg(args, 1, name);
      const items = list.a.slice(), results = new Array(items.length);
      for (let i = 0; i < items.length; i++) results[i] = fn(items[i]);
      return list.fixed ? newArray(results) : newList(results);
    });
    // 함수가 참을 돌려준 원소만으로 새 배열/리스트 (같은 종류, 같은 원소 타입, Jyuno 1.10.0)
    f('filter', (args, name) => {
      const list = colTarget(args, name);
      const fn = functionArg(args, 1, name);
      const items = list.a.slice(), results = [];
      for (const item of items) if (truthy(fn(item))) results.push(item);
      return createLike(list, results);
    });
    f('reverse', (args, name) => { const list = colTarget(args, name); list.a.reverse(); return list; });
    f('shuffle', (args, name) => {
      const list = colTarget(args, name);
      const a = list.a;
      for (let i = a.length - 1; i > 0; i--) { const j = Math.floor(Math.random() * (i + 1)); const t = a[i]; a[i] = a[j]; a[j] = t; }
      return list;
    });
    f('contains', (args, name) => colIndexOf(args, name) >= 0);
    f('indexof', colIndexOf);
    f('slice', (args, name) => {
      const list = colTarget(args, name);
      if (args.length < 2) throw err(`${name}: 시작 인덱스가 필요합니다.`);
      const len = list.a.length;
      const start = intArg(args[1], '시작 인덱스', 0, len, name);
      const end = args.length > 2 ? intArg(args[2], '끝 인덱스', start, len, name) : len;
      return createLike(list, list.a.slice(start, end));
    });
    f('join', (args, name) => {
      const list = colTarget(args, name);
      const separator = args.length > 1 ? str(args[1]) : '';
      return list.a.map(str).join(separator);
    });
    f('new', (args, name) => {
      if (args.length === 0) throw err(`${name}: 길이가 필요합니다.`);
      const length = intArg(args[0], '길이', 0, MAX_LENGTH, name);
      memReserve(8 * length);
      const items = new Array(length).fill(args.length > 1 ? own(args[1]) : null);
      return array ? newArray(items) : newList(items);
    });
    // 1.4.2
    f('copy', (args, name) => { const list = colTarget(args, name); return createLike(list, list.a.slice()); });
    f('lastindexof', (args, name) => {
      const list = colTarget(args, name);
      if (args.length < 2) throw err(`${name}: 찾을 값이 필요합니다.`);
      const a = list.a;
      for (let i = a.length - 1; i >= 0; i--) if (sameS(a[i], args[1])) return i;
      return -1;
    });
    f('count', (args, name) => {
      const list = colTarget(args, name);
      if (args.length < 2) throw err(`${name}: 셀 값이 필요합니다.`);
      let n = 0;
      for (const x of list.a) if (sameS(x, args[1])) n++;
      return n;
    });
    f('distinct', (args, name) => {
      const list = colTarget(args, name);
      if (list.a.some((x) => x instanceof JStruct)) { // 구조체 값은 필드끼리 비교 (키를 만들수 없으므로 하나씩)
        const items = [];
        for (const x of list.a) if (!setFind(items, x)) items.push(x); // NaN은 어떤 값과도 같지 않음
        return createLike(list, items);
      }
      const seen = new Set(), items = [];
      for (const x of list.a) {
        const k = sameKey(x);
        if (k === null) { items.push(x); continue; } // NaN은 어떤 값과도 같지 않음
        if (!seen.has(k)) { seen.add(k); items.push(x); }
      }
      return createLike(list, items);
    });
    f('binary_search', (args, name) => {
      const list = colTarget(args, name);
      if (args.length < 2) throw err(`${name}: 찾을 값이 필요합니다.`);
      const a = list.a;
      let low = 0, high = a.length;
      while (low < high) {
        const middle = low + ((high - low) >> 1);
        if (sortCompare(a[middle], args[1]) < 0) low = middle + 1; else high = middle;
      }
      if (low < a.length && sortCompare(a[low], args[1]) === 0) return low;
      return -low - 1;
    });
    f('fill', (args, name) => {
      const list = colTarget(args, name);
      const v = own(fitOrThrow(list, args.length > 1 ? args[1] : null, name));
      list.a.fill(v);
      return list;
    });
    const extreme = (sign) => (args, name) => {
      const list = colTarget(args, name);
      const a = list.a;
      if (a.length === 0) throw err(`${name}: 빈 컬렉션입니다.`);
      let best = a[0];
      for (let i = 1; i < a.length; i++) if (sign * sortCompare(a[i], best) > 0) best = a[i];
      return best;
    };
    f('min', extreme(-1));
    f('max', extreme(1));
    f('sum', (args, name) => {
      const list = colTarget(args, name);
      let sum = 0;
      for (const x of list.a) {
        if (tryReal(x) === undefined) throw err(`${name}: '${show(x)}'은/는 숫자가 아닙니다.`);
        sum = vadd(sum, x);
      }
      return sum;
    });
    f('range', (args, name) => colRange(args, array, name));
  }
  const l = (n, fn) => { const name = `list.${n}`; builtins[name] = (args) => fn(args, name); };
  l('push', (args, name) => {
    const list = colTarget(args, name);
    resizable(list, name);
    const values = [];
    for (let i = 1; i < args.length; i++) values.push(own(fitOrThrow(list, args[i], name)));
    memAlloc(8 * values.length);
    for (const v of values) list.a.push(v);
    return list;
  });
  l('pop', (args, name) => {
    const list = colTarget(args, name);
    resizable(list, name);
    if (list.a.length === 0) throw err(`${name}: 빈 리스트에서 원소를 꺼낼수 없습니다.`);
    return list.a.pop();
  });
  l('insert', (args, name) => {
    const list = colTarget(args, name);
    resizable(list, name);
    if (args.length < 3) throw err(`${name}: 리스트, 인덱스, 값이 필요합니다.`);
    const at = intArg(args[1], '인덱스', 0, list.a.length, name);
    memAlloc(8);
    list.a.splice(at, 0, own(fitOrThrow(list, args[2], name)));
    return list;
  });
  l('removeat', (args, name) => {
    const list = colTarget(args, name);
    resizable(list, name);
    if (args.length < 2) throw err(`${name}: 제거할 인덱스가 필요합니다.`);
    if (list.a.length === 0) throw err(`${name}: 빈 리스트에서 원소를 제거할수 없습니다.`);
    const at = intArg(args[1], '인덱스', 0, list.a.length - 1, name);
    return list.a.splice(at, 1)[0];
  });
  l('remove', (args, name) => {
    const list = colTarget(args, name);
    resizable(list, name);
    const at = colIndexOf(args, name);
    if (at < 0) return false;
    list.a.splice(at, 1);
    return true;
  });
  l('clear', (args, name) => {
    const list = colTarget(args, name);
    resizable(list, name);
    list.a.length = 0;
    return list;
  });
}
addCollectionBuiltins();

// ───────────── 문자열 함수 (string.*, Jyuno 1.4.2의 Strings.cs) ─────────────
// 찾기/비교는 서수(UTF-16 코드) 기준: JS의 문자열 비교/indexOf와 같음
// 공백 문자: C#의 char.IsWhiteSpace (JS의 \s와 다름: U+0085 포함, U+FEFF 제외)
const WHITESPACE = new Set([0x9, 0xa, 0xb, 0xc, 0xd, 0x20, 0x85, 0xa0, 0x1680, 0x2000, 0x2001, 0x2002, 0x2003, 0x2004, 0x2005, 0x2006, 0x2007, 0x2008, 0x2009, 0x200a, 0x2028, 0x2029, 0x202f, 0x205f, 0x3000]);
const WHITESPACE_RE = /[\t\n\v\f\r \u0085\u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000]/;
// C#의 ToUpperInvariant/ToLowerInvariant: 한 글자를 한 글자로 바꾸는 단순 대소문자 변환
// (JS의 toUpperCase는 'ß' → 'SS'처럼 길이가 바뀌는 변환도 하므로, 한 글자로 바뀌는 경우만 사용하고 .NET과 다른 글자는 따로 지정)
const UPPER_FIX = new Map([[0x131, 0x131], [0x17f, 0x17f], [0x1fb3, 0x1fbc], [0x1fc3, 0x1fcc], [0x1ff3, 0x1ffc]]);
for (const base of [0x1f80, 0x1f90, 0x1fa0]) for (let i = 0; i < 8; i++) UPPER_FIX.set(base + i, base + 8 + i);
function invariantCase(s, upper) {
  if (/^[\x00-\x7f]*$/.test(s)) return upper ? s.toUpperCase() : s.toLowerCase();
  let out = '';
  for (const ch of s) {
    if (upper) {
      const fixed = UPPER_FIX.get(ch.codePointAt(0));
      if (fixed !== undefined) { out += String.fromCodePoint(fixed); continue; }
    }
    const m = upper ? ch.toUpperCase() : ch.toLowerCase();
    out += m.length === ch.length && m.codePointAt(0) !== undefined && String.fromCodePoint(m.codePointAt(0)) === m ? m : ch;
  }
  return out;
}
function addStringBuiltins() {
  const need = (args, n, name) => { if (args.length < n) throw err(`${name}: 인자가 ${n}개 이상 필요합니다.`); };
  const text = (args, i, name) => {
    const v = args[i];
    if (typeof v === 'string') return v;
    if (v === null) throw nullError();
    throw err(`${name}: '${show(v)}'은/는 문자열이 아닙니다.`);
  };
  const textOrNull = (args, i, name) => (args[i] === null ? null : text(args, i, name));
  const trimBy = (s, set, start, end) => {
    let a = 0, b = s.length;
    if (start) while (a < b && set.has(s.charCodeAt(a))) a++;
    if (end) while (b > a && set.has(s.charCodeAt(b - 1))) b--;
    return s.slice(a, b);
  };
  const trim = (start, end) => (args, name) => {
    need(args, 1, name);
    const s = text(args, 0, name);
    const chars = args.length > 1 ? text(args, 1, name) : null;
    let set = WHITESPACE;
    if (chars !== null && chars.length > 0) { set = new Set(); for (let i = 0; i < chars.length; i++) set.add(chars.charCodeAt(i)); }
    return trimBy(s, set, start, end);
  };
  const pad = (left) => (args, name) => {
    need(args, 2, name);
    const s = text(args, 0, name);
    const width = intArg(args[1], '길이', 0, STRING_MAX, name);
    memReserve(2 * width);
    memAlloc(2 * width);
    let fill = ' ';
    if (args.length > 2) {
      const c = text(args, 2, name);
      if (c.length !== 1) throw err(`${name}: 채울 글자는 한 글자여야 합니다. ('${c}')`);
      fill = c;
    }
    return left ? s.padStart(width, fill) : s.padEnd(width, fill);
  };
  const functions = {
    concat: (args) => args.map(str).join(''),
    join: (args, name) => {
      need(args, 1, name);
      const separator = str(args[0]);
      if (args.length === 2 && args[1] instanceof JList) return args[1].a.map(str).join(separator);
      return args.slice(1).map(str).join(separator);
    },
    format: (args, name) => {
      need(args, 1, name);
      const format = text(args, 0, name);
      try { return composite(format, args.slice(1)); } catch (e) {
        if (e instanceof FormatError) throw err(`${name}: 형식 문자열이 올바르지 않습니다: "${format}"`);
        throw e;
      }
    },
    compare: (args, name) => {
      need(args, 2, name);
      const a = textOrNull(args, 0, name), b = textOrNull(args, 1, name);
      if (a === b) return 0;
      if (a === null) return -1;
      if (b === null) return 1;
      return a < b ? -1 : 1;
    },
    equals: (args, name) => {
      need(args, 2, name);
      const a = textOrNull(args, 0, name), b = textOrNull(args, 1, name);
      if (args.length > 2 && truthy(args[2])) return a === null || b === null ? a === b : invariantCase(a, true) === invariantCase(b, true);
      return a === b;
    },
    isnullorempty: (args, name) => { need(args, 1, name); const s = textOrNull(args, 0, name); return s === null || s === ''; },
    isnullorwhitespace: (args, name) => {
      need(args, 1, name);
      const s = textOrNull(args, 0, name);
      if (s === null) return true;
      for (let i = 0; i < s.length; i++) if (!WHITESPACE.has(s.charCodeAt(i))) return false;
      return true;
    },
    indexof: (args, name) => {
      need(args, 2, name);
      const s = text(args, 0, name), value = text(args, 1, name);
      const start = args.length > 2 ? intArg(args[2], '시작 인덱스', 0, s.length, name) : 0;
      return s.indexOf(value, start);
    },
    lastindexof: (args, name) => { need(args, 2, name); return text(args, 0, name).lastIndexOf(text(args, 1, name)); },
    contains: (args, name) => { need(args, 2, name); return text(args, 0, name).includes(text(args, 1, name)); },
    startswith: (args, name) => { need(args, 2, name); return text(args, 0, name).startsWith(text(args, 1, name)); },
    endswith: (args, name) => { need(args, 2, name); return text(args, 0, name).endsWith(text(args, 1, name)); },
    replace: (args, name) => {
      need(args, 3, name);
      const s = text(args, 0, name), old = text(args, 1, name);
      if (old.length === 0) throw err(`${name}: 바꿀 문자열은 빈 문자열일수 없습니다.`);
      return s.split(old).join(textOrNull(args, 2, name) ?? '');
    },
    substring: (args, name) => {
      need(args, 2, name);
      const s = text(args, 0, name);
      const start = intArg(args[1], '시작 인덱스', 0, s.length, name);
      const length = args.length > 2 ? intArg(args[2], '길이', 0, s.length - start, name) : s.length - start;
      return s.slice(start, start + length);
    },
    insert: (args, name) => {
      need(args, 3, name);
      const s = text(args, 0, name);
      const at = intArg(args[1], '인덱스', 0, s.length, name);
      return s.slice(0, at) + text(args, 2, name) + s.slice(at);
    },
    remove: (args, name) => {
      need(args, 2, name);
      const s = text(args, 0, name);
      const start = intArg(args[1], '시작 인덱스', 0, s.length, name);
      const count = args.length > 2 ? intArg(args[2], '개수', 0, s.length - start, name) : s.length - start;
      return s.slice(0, start) + s.slice(start + count);
    },
    toupper: (args, name) => { need(args, 1, name); return invariantCase(text(args, 0, name), true); },
    tolower: (args, name) => { need(args, 1, name); return invariantCase(text(args, 0, name), false); },
    trim: trim(true, true),
    trimstart: trim(true, false),
    trimend: trim(false, true),
    padleft: pad(true),
    padright: pad(false),
    split: (args, name) => {
      need(args, 1, name);
      const s = text(args, 0, name);
      memReserve(40 * s.length);
      if (args.length === 1) return new JList('string', true, s.split(WHITESPACE_RE));
      const separator = text(args, 1, name);
      return new JList('string', true, separator === '' ? [s] : s.split(separator));
    },
    tochararray: (args, name) => { need(args, 1, name); const s = text(args, 0, name); memReserve(40 * s.length); memAlloc(32 * s.length); return new JList('string', true, s.split('')); },
    charcode: (args, name) => {
      need(args, 1, name);
      const s = text(args, 0, name);
      if (s.length === 0) throw err(`${name}: 빈 문자열입니다.`);
      const at = args.length > 1 ? intArg(args[1], '인덱스', 0, s.length - 1, name) : 0;
      return s.charCodeAt(at);
    },
    fromcharcode: (args, name) => {
      let out = '';
      for (const v of args) out += String.fromCharCode(intArg(v, '문자 코드', 0, 65535, name));
      return out;
    },
  };
  for (const [n, fn] of Object.entries(functions)) { const name = `string.${n}`; builtins[name] = (args) => fn(args, name); }
}
addStringBuiltins();

// ───────────── 복합 서식 (string.Format) ─────────────
class FormatError extends Error {}
function composite(format, args) {
  let out = '';
  const n = format.length;
  let i = 0;
  while (i < n) {
    const c = format[i];
    if (c === '}') {
      if (format[i + 1] === '}') { out += '}'; i += 2; continue; }
      throw new FormatError();
    }
    if (c !== '{') { out += c; i++; continue; }
    if (format[i + 1] === '{') { out += '{'; i += 2; continue; }
    i++;
    let idx = '';
    while (i < n && format[i] >= '0' && format[i] <= '9') idx += format[i++];
    if (idx === '') throw new FormatError();
    while (i < n && format[i] === ' ') i++;
    let align = 0;
    if (format[i] === ',') {
      i++;
      while (i < n && format[i] === ' ') i++;
      let a = '';
      if (format[i] === '-') a += format[i++];
      while (i < n && format[i] >= '0' && format[i] <= '9') a += format[i++];
      if (a === '' || a === '-') throw new FormatError();
      align = parseInt(a, 10);
      while (i < n && format[i] === ' ') i++;
    }
    let spec = null;
    if (format[i] === ':') {
      i++;
      spec = '';
      while (i < n && format[i] !== '}') {
        if (format[i] === '{') throw new FormatError();
        spec += format[i++];
      }
    }
    if (format[i] !== '}') throw new FormatError();
    i++;
    const k = parseInt(idx, 10);
    if (k >= args.length) throw new FormatError();
    let s = formatValue(args[k], spec);
    if (Math.abs(align) > s.length) {
      if (Math.abs(align) > STRING_MAX) throw err(`문자열이 너무 깁니다. (${Math.abs(align)}자, 최대 536,870,912자)`);
      memReserve(2 * Math.abs(align));
      s = align > 0 ? s.padStart(align) : s.padEnd(-align);
    }
    memAlloc(2 * s.length);
    out += s;
  }
  return out;
}
function group(intDigits) { return intDigits.replace(/\B(?=(\d{3})+(?!\d))/g, ','); }
function formatValue(v, spec) {
  if (v === null) return '';
  const isNum = typeof v === 'number' || typeof v === 'bigint' || v instanceof JDouble;
  if (!spec || !isNum) return str(v);
  const integer = isInt(v);
  const m = /^([A-Za-z])(\d{0,2})$/.exec(spec);
  if (m) {
    const f = m[1], p = m[2] === '' ? null : +m[2];
    const x = integer ? Number(v) : tryReal(v);
    switch (f.toUpperCase()) {
      case 'D':
        if (!integer) break;
        { const neg = v < 0; const d = (neg ? -BigInt(v) : BigInt(v)).toString(); return (neg ? '-' : '') + (p ? d.padStart(p, '0') : d); }
      case 'X':
        if (!integer) break;
        { let h = BigInt.asUintN(64, BigInt(v)).toString(16); if (f === 'X') h = h.toUpperCase(); return p ? h.padStart(p, '0') : h; }
      case 'F': return fixedOf(x, p ?? 2, false);
      case 'N': return fixedOf(x, p ?? 2, true);
      case 'P': return fixedOf(x * 100, p ?? 2, true) + ' %';
      case 'E': {
        const s = x.toExponential(p ?? 6);
        const [mt, ex] = s.split('e');
        const e = +ex;
        return mt + (f === 'e' ? 'e' : 'E') + (e < 0 ? '-' : '+') + String(Math.abs(e)).padStart(3, '0');
      }
      case 'G': case 'R': if (p === null || f.toUpperCase() === 'R') return str(v); break;
    }
    throw new JyunoError(`Native JS: 형식 '${spec}'은/는 아직 지원하지 않습니다.`);
  }
  const cm = /^([#0,]*)(?:\.([#0]*))?$/.exec(spec);
  if (cm) {
    const x = integer ? Number(v) : tryReal(v);
    const ip = cm[1], fp = cm[2] ?? '';
    const minFrac = (fp.match(/0/g) || []).length, maxFrac = fp.length;
    let s = Math.abs(x).toFixed(maxFrac);
    if (maxFrac > minFrac) s = s.replace(new RegExp(`0{1,${maxFrac - minFrac}}$`), '').replace(/\.$/, '');
    let [ints, frac] = s.split('.');
    const minInt = (ip.match(/0/g) || []).length;
    if (ints === '0' && minInt === 0) ints = '';
    ints = ints.padStart(minInt, '0');
    if (ip.includes(',')) ints = group(ints);
    const body = frac ? `${ints}.${frac}` : ints;
    return (x < 0 && /[1-9]/.test(body) ? '-' : '') + body;
  }
  throw new JyunoError(`Native JS: 형식 '${spec}'은/는 아직 지원하지 않습니다.`);
}
function fixedOf(x, p, grouping) {
  if (x !== x) return 'NaN';
  if (!isFinite(x)) return x > 0 ? 'Infinity' : '-Infinity';
  let s = Math.abs(x).toFixed(p);
  if (grouping) { const [a, b] = s.split('.'); s = group(a) + (b !== undefined ? '.' + b : ''); }
  return (x < 0 && /[1-9]/.test(s) ? '-' : '') + s;
}
// Strings.Format: console.write/writeline의 형식 문자열 (첫번째 인자도 {0})
function formatArgs(args) {
  if (typeof args[0] !== 'string') throw err(`형식 문자열은 문자열이어야 합니다. ('${show(args[0])}')`);
  try { return composite(args[0], args); } catch (e) {
    if (e instanceof FormatError) throw err(`형식 문자열이 올바르지 않습니다: "${args[0]}"`);
    throw e;
  }
}

// 플레이그라운드 결과 표시 (JyunoSandbox.Describe / TypeName)
function describe(v) {
  if (v === null) return 'null';
  if (typeof v === 'string') return JSON.stringify(v);
  if (typeof v === 'boolean') return v ? 'true' : 'false';
  return str(v);
}
function typeName(v) {
  if (v === null) return 'null';
  if (isInt(v)) return 'int';
  if (typeof v === 'number' || v instanceof JDouble) return 'double';
  if (typeof v === 'string') return 'string';
  if (typeof v === 'boolean') return 'bool';
  if (v instanceof JList) return v.fixed ? `${ELEM_NAME[v.e]}[]` : 'List`1';
  if (typeof v === 'function') return 'func'; // 함수 값 (Jyuno 1.10.0)
  return 'object';
}

// ───────────── 인자 3개의 빠른 경로 (Jyuno 1.3.4의 호출 자리 특화와 같은 범위) ─────────────
function add3(a, b, c) { return typeof a === 'number' && typeof b === 'number' && typeof c === 'number' ? add2(add2(a, b), c) : builtins.add([a, b, c]); }
function mul3(a, b, c) { return typeof a === 'number' && typeof b === 'number' && typeof c === 'number' ? mul2(mul2(a, b), c) : builtins.mul([a, b, c]); }

// ───────────── 표준 호스트: 콘솔과 수학 (Jyuno의 AddConsole/AddMath, JyunoWeb의 JyunoHost) ─────────────
// System.IO.StringReader처럼 줄/글자를 읽음
class StringReader {
  constructor(s) { this.s = s; this.p = 0; }
  readLine() {
    const s = this.s;
    if (this.p >= s.length) return null;
    let i = this.p;
    while (i < s.length && s[i] !== '\n' && s[i] !== '\r') i++;
    const line = s.slice(this.p, i);
    if (i < s.length && s[i] === '\r' && s[i + 1] === '\n') i++;
    this.p = i + 1;
    return line;
  }
  read() { return this.p < this.s.length ? this.s.charCodeAt(this.p++) : -1; }
}
const textOf = (v) => (v === null ? null : str(v));
function addConsole(host, io) {
  host.set('console.write', { kind: 'func', fn: (a) => {
    if (a.length === 0) return null;
    if (a.length === 1) io.write(textOf(a[0]) ?? 'null');
    else io.write(formatArgs(a[0] === null ? ['null', ...a.slice(1)] : a));
    return null;
  } });
  host.set('console.writeline', { kind: 'func', fn: (a) => {
    if (a.length === 0) io.write('\n');
    else if (a.length === 1) io.write((textOf(a[0]) ?? '') + '\n');
    else { if (a[0] === null) throw nullError(); io.write(formatArgs(a) + '\n'); }
    return null;
  } });
  host.set('console.readline', { kind: 'func', fn: () => io.readLine() });
  host.set('console.read', { kind: 'func', fn: () => { const c = io.read(); return c < 0 ? null : String.fromCharCode(c); } }); // 입력이 끝났다면 null (Jyuno 1.6.2)
  host.set('console.clear', { kind: 'func', fn: () => { io.clear(); return null; } });
  let title = 'Jyuno';
  host.set('console.title', { kind: 'var', get: () => title, set: (v) => { const t = textOf(v); if (t === null) throw nullError(); title = t; io.title(t); } });
}
// 런타임 명령어 (Jyuno 1.8.0, JyunoCommandSetup.Runtime): Native JS에서는 runtime.exit와 runtime.memorylimit만 쓸수 있음 (runtime.load, interpret, runtime.interpreters는 변환할 때 오류)
function addRuntime(host, memoryLimit) {
  host.set('runtime.exit', { kind: 'func', fn: (args) => {
    if (args.length > 1) throw new JyunoError('runtime.exit 다음에는 끝낼 때 돌려줄 값 하나만 올수 있습니다.');
    throw new JyunoExit(args.length === 0 ? null : args[0]);
  } });
  host.set('runtime.memorylimit', { kind: 'var', get: () => memoryLimit, set: () => { throw new JyunoError("'runtime.memorylimit'은/는 읽기 전용이므로 값을 대입할수 없습니다."); } });
}
function addMath(host) {
  for (const k of Object.keys(mathFunctions)) host.set(k, { kind: 'func', fn: mathFunctions[k] });
  for (const k of Object.keys(mathConstants)) host.set(k, { kind: 'const', value: mathConstants[k] });
}


// ───────────── 생성 코드가 쓰는 도우미 ─────────────
const R = { U, JDouble, JList, JConst, Early, EARLY_NULL, JStruct, copyValue, own, equalS2, truthy, forItems, repeatCount, add2, sub2, mul2, div2, mod2, equal2, less2, greater2, and2, or2, not1, length1, add3, mul3,
  opEq, opNe, opLt, opGt, opLe, opGe, opXor, opShl, opShr, opNeg, opPlus, opNot, opCom };

function helpers(meta) {
  const E = (m, t = null) => new JyunoError(m, t);
  const noValue = (name) => { throw E(`'${name}'에서 값을 가져올수 없습니다.`); };
  const notVar = (name) => { throw E(`'${name}'은/는 변수가 아닙니다.`); };
  const noSubstitute = () => { throw E('런타임에서 변수 대입 연산을 허용하지 않습니다.'); };
  return {
    $B: builtins,
    $roots: MEM.roots,
    $temps: MEM.temps,
    // 인자 자리의 이름: 함수라면 함수 값 (Jyuno 1.10.0, 이전에는 오류)
    $rv(h, name) { return h instanceof JConst ? h.v : h; },
    // 구조체 값(self)의 멤버: 구조체 함수라면 그 구조체 값에 묶은 함수 값
    $rvm(self, h, name) {
      if (typeof h === 'function') return h.$fx === undefined ? boundMethod(self, h, 'func ' + name) : h;
      return h instanceof JConst ? h.v : h;
    },
    $fvb: builtinValue,
    $fvh: hostValue,
    $chkSet(h, name, v) { if (typeof h === 'function') notVar(name); if (h instanceof JConst) throw E('상수를 변경할수 없습니다.'); return v; },
    $localSet(h, name, v) { if (h === U) return v; if (typeof h === 'function') notVar(name); if (h instanceof JConst) throw E('상수를 변경할수 없습니다.'); return v; },
    $call(h, hasArgs, closed, argsFn) {
      if (typeof h === 'function') return h(...argsFn());
      const v = h instanceof JConst ? h.v : h instanceof HostVar ? h.get() : h;
      if (typeof v === 'function') return v(...argsFn()); // 함수 값을 담은 변수 (Jyuno 1.10.0)
      if (!hasArgs) return v;
      if (v instanceof JList) {
        const a = argsFn();
        switch (a.length) {
          case 0: return v;
          case 1: return listGet(v, a[0]);
          case 2: if (meta.blockSubstitute) noSubstitute(); return listSet(v, a[0], a[1]);
          default: throw E("배열/리스트는 '(이름) (인덱스)' 또는 '(이름) (인덱스) (값)' 형식으로만 쓸수 있습니다.");
        }
      }
      return closed ? new Early(v) : v;
    },
    $lget: listGet,
    $lset: listSet,
    $rc1: (a) => repeatCount([a]),
    $grammar(line, msg) { throw new GrammarSignal(line, msg); },
    $noValue: noValue,
    $unknownVar(name) { throw E(`'${name}'은/는 알수없는 변수/함수 입니다.`); },
    $unknownCall(name) { throw E(`'${name}'은/는 존재하지 않는 함수/변수/명령어 입니다.`); },
    $notVar: notVar,
    $constAssign() { throw E('상수에 값을 대입할수 없습니다.'); },
    $noSubstitute: noSubstitute,
    $cannotProcess() { throw E('처리할수 없습니다.'); },
    $parenError() { throw E("괄호 '(' 다음에는 ')'로 끝나야만 합니다."); },
    $badIndexArgs() { throw E("배열/리스트는 '(이름) (인덱스)' 또는 '(이름) (인덱스) (값)' 형식으로만 쓸수 있습니다."); },
    $forSyntax() { throw E("for는 'for (이름) (배열/리스트/문자열)' 형식으로만 쓸수 있습니다."); },
    $forArity() { throw E('for 다음에는 변수 이름과 순회할 값 하나만 와야 합니다.'); },
    $funcSyntax() { throw E('func 다음에는 함수 이름 하나만 와야 합니다.'); },
    $paramSyntax() { throw E('param 다음에는 파라미터 이름 하나만 와야 합니다.'); },
    $localSyntax() { throw E('local 다음에는 변수 이름이 와야 합니다.'); },
    $localForm() { throw E("local은 'local (이름)' 또는 'local (이름) = (값)' 형식으로만 쓸수 있습니다."); },
    $gotoMissing() { throw E('이동할 값을 넣지 않았습니다.'); },
    $gotoFail(v, line) {
      const n = tryInt(v);
      if (n === undefined) throw E('실행 위치는 음이 아닌 정수여야 합니다.');
      if (n < 0) throw E('실행 위치를 음수로 이동할수 없습니다.');
      if (n > meta.lineCount) throw E('실행 위치가 스크립트의 범위를 벗어났습니다.');
      const o = n < meta.lineCount ? ownerOf(Number(n)) : -1;
      if (o !== ownerOf(line)) throw E('goto로 함수 안팎을 넘나들수 없습니다.');
      // try/catch 본문 안쪽으로는 인터프리터에서도 이동할수 없음 (Jyuno 1.7.0, 잡을수 있는 오류)
      if (n < meta.lineCount && !canEnterTry(line, Number(n))) throw E('goto로 try/catch 블록 안쪽으로 들어갈수 없습니다.');
      throw new JyunoLimitError(`Native JS 제약: goto로 ${n}번 줄로 이동할수 없습니다. (같은 블록이나 바깥 블록의 레이블/줄로만 이동할수 있습니다)`, 'NativeJsRestriction');
    },
    $tooDeep() { throw new JyunoLimitError('함수 호출이 너무 깊습니다. (최대 200번)'); },
    $structSyntax() { throw E('struct 다음에는 구조체 이름 하나만 와야 합니다.'); },
    // 구조체 함수를 이름이 정해지지 않은 자리에서 부를 때: 구조체 값을 this로 묶음
    $bm(self, h) { return typeof h === 'function' ? h.bind(self) : h; },
    // 구조체 값을 변수(prefix)에 넣으면 같은 영역에 직접 만든 'prefix.path' 이름은 덮어써져 사라짐
    $unbindIf(s, path, cur) {
      for (const p of path) { if (!(s instanceof JStruct)) return cur; s = s[p]; if (s === undefined || s === U) return cur; }
      return U;
    },
    $aliasDefine(name) { throw new JyunoLimitError(`Native JS 제약: 구조체 값의 멤버 이름 '${name}'을/를 다시 정의할수 없습니다.`, 'NativeJsRestriction'); },
    // 연산자를 잘못 쓴 식, 다시 정의할수 없는 연산자 (Jyuno 1.6.0)
    $fail(message) { throw E(message); },
    // ── try/catch, throw (Jyuno 1.7.0) ──
    // catch로 잡을수 있는 오류: 스크립트의 오류(JyunoError)와 던진 값. 한도/제약 오류, 문법 오류(GrammarSignal), ttl의 시간 제한, 호스트의 다른 예외(출력 제한 등), JS의 스택 부족은 잡지 않음
    $catchable(e) { return e instanceof JyunoError && !(e instanceof JyunoLimitError); },
    // catch 변수에 넣을 값: 던진 값, 오류라면 메시지
    $caught(e) { return e instanceof JyunoThrown ? e.value : e.message; },
    $thrown(v, line) {
      const limit = Error.stackTraceLimit;
      Error.stackTraceLimit = 0;
      const e = new JyunoThrown(v, line);
      Error.stackTraceLimit = limit;
      return e;
    },
    $throwArity() { throw E('throw 다음에는 던질 값 하나만 와야 합니다.'); },
    // ── ttl (Jyuno 1.7.0) ──
    $TT: TTL,
  };
  // goto로 from 줄에서 to 줄로 이동할때 try/catch 본문 안쪽으로 들어가지 않는지 (Interpreter.BlockMap.CanEnter, meta.tryRegion: 줄마다 가장 안쪽 try 줄 * 2 + catch 본문인지, 없다면 -1)
  function canEnterTry(from, to) {
    const region = meta.tryRegion;
    if (!region || region[to] < 0) return true;
    for (let r = region[from]; r >= 0; r = region[r >> 1]) {
      if (r === region[to]) return true;
    }
    return false;
  }
  // 줄이 속한 함수 줄 (meta.functions: [시작 줄, endfunc 줄] 목록, 안쪽 함수가 뒤에 옴)
  function ownerOf(line) {
    let o = -1;
    for (const [start, end] of meta.functions) if (start < line && line <= end) o = start;
    return o;
  }
}

// 생성 코드가 호스트 함수/변수를 가져가는 통로 (없는 이름은 쓸때 C#과 같은 오류)
function hostApi(host) {
  const missing = (name) => { throw new JyunoError(`'${name}'은/는 존재하지 않는 함수/변수/명령어 입니다.`); };
  return {
    fn(name) { const e = host.get(name); return e && e.kind === 'func' ? e.fn : () => missing(name); },
    var(name) { const e = host.get(name); return e && e.kind === 'var' ? new HostVar(e.get, e.set) : new HostVar(() => missing(name), () => missing(name)); },
    holder(name) {
      const e = host.get(name);
      if (!e) return new HostVar(() => missing(name), () => missing(name));
      if (e.kind === 'const') return new HostVar(() => e.value, () => { throw new JyunoError('상수에 값을 대입할수 없습니다.'); });
      if (e.kind === 'func') { const f = e.fn; return (...a) => f(a); }
      return new HostVar(e.get, e.set);
    },
  };
}

// ───────────── 오류 위치: 스택 트레이스에서 생성 코드의 줄을 찾아 Jyuno 줄로 바꿈 (실행 중에는 비용 없음) ─────────────
const FRAME_RE = /([^\s()@]+):(\d+):\d+\)?\s*$/;
function frames(e) {
  const stack = e && typeof e.stack === 'string' ? e.stack : '';
  const out = [];
  for (const l of stack.split('\n')) { const m = FRAME_RE.exec(l); if (m) out.push({ file: m[1], line: +m[2] }); }
  return out;
}

function createProgram(factory, meta) {
  let base = null; // { file, offset }
  const where = () => {
    if (base) return base;
    const f = frames(meta.probe)[0];
    base = f ? { file: f.file, offset: f.line - meta.probeLine } : { file: null, offset: 0 };
    return base;
  };
  function errorLine(e) {
    const b = where();
    if (b.file === null) return -1;
    for (const f of frames(e)) {
      if (f.file !== b.file) continue;
      const l = meta.lineMap[f.line - b.offset - meta.bodyLine];
      if (l === -2) continue; // 함수 머리(호출 깊이 검사): 호출한 줄로
      if (l !== undefined && l >= 0) return l;
    }
    return -1;
  }
  /**
   * 프로그램을 실행합니다.
   * options.write(text): 출력 (기본: 모아서 output으로 돌려줌)
   * options.input: console.readline/console.read가 읽을 문자열, 또는 options.readLine()/options.read()
   * options.host: 추가 호스트 { 이름: 함수(args) | { kind: 'func', fn } | { kind: 'var', get, set } | { kind: 'const', value } }
   * options.files: 파일/디렉토리/경로 명령어(file.*, directory.*, path.*, JyunoSdk 0.7.0부터)가 쓸 파일 시스템
   *   { fs: Node.js의 fs와 같은 동기 API, platform: 'linux' | 'darwin' | 'win32', cwd(), chdir(path), env: 환경 변수 } (생략한 것은 Node.js의 fs와 process)
   *   false라면 이 명령어들을 등록하지 않음 (스크립트가 쓰면 없는 명령어 오류)
   * options.memoryLimit: 스크립트가 붙잡고 있을수 있는 메모리의 대략적인 최대 크기 (바이트, 기본 256MB, 0은 제한 없음, JyunoSdk 0.6.0부터)
   *   넘으면 V8이 프로세스/탭을 끝내기 전에 JyunoError로 멈춤 (MemoryGuard로 변환한 코드만 붙잡고 있는 값을 재고, 아니라면 큰 값 하나만 확인)
   * 결과: { status: 'ok' | 'error' | 'grammar', value, text, type, message, line, exceptionType, output }
   *   잡히지 않은 throw로 끝나면 thrown: 던진 값 (JyunoSdk 0.7.0부터)
   */
  function run(options = {}) {
    let output = '';
    const reader = new StringReader(options.input ?? '');
    const io = {
      write: options.write ?? ((s) => { output += s; }),
      readLine: options.readLine ?? (() => reader.readLine()),
      read: options.read ?? (() => reader.read()),
      clear: options.clear ?? (() => { if (!options.write) output = ''; }),
      title: options.title ?? (() => {}),
    };
    const memoryLimit = options.memoryLimit ?? DEFAULT_MEMORY_LIMIT;
    if (!(memoryLimit >= 0)) throw new RangeError('memoryLimit은 0 이상이어야 합니다. (0은 제한 없음)');
    const host = new Map();
    addConsole(host, io);
    addMath(host);
    // 파일, 디렉토리, 경로 (Jyuno 1.7.1): 변환한 코드가 쓸 때만 (addFiles는 jyuno-runtime-files.js), options.files: false라면 등록하지 않음 (없는 명령어 오류)
    if (meta.files && options.files !== false) addFiles(host, options);
    // runtime.exit, runtime.memorylimit (Jyuno 1.8.0): 런타임 명령어를 켜고 변환한 코드가 쓸 때만
    if (meta.runtime) addRuntime(host, memoryLimit);
    // 시간 명령어 (Jyuno 1.9.0의 datetime, timespan): 변환한 코드가 쓸 때만 (addDateTime은 jyuno-runtime-datetime.js)
    if (meta.datetime) addDateTime(host);
    // 프로그램이 추가한 함수에는 구조체 값의 복사본을 넘김 (C#의 StructValue와 같음)
    const ownArgs = (fn) => (args) => fn(args.map(own));
    for (const [name, e] of Object.entries(options.host ?? {})) host.set(name, typeof e === 'function' ? { kind: 'func', fn: ownArgs(e) } : e && e.kind === 'func' ? { ...e, fn: ownArgs(e.fn) } : e);
    // 메모리 한도 (호스트 함수가 다른 프로그램을 실행할수 있으므로 끝나면 되돌림)
    const savedMem = { ...MEM };
    Object.assign(MEM, { limit: memoryLimit, guard: !!meta.memoryGuard && memoryLimit > 0, used: 0, live: 0, next: memoryLimit > 0 ? MEM_MIN_STEP : Infinity, roots: [], temps: [] });
    let main;
    try { main = factory(R, helpers(meta), hostApi(host)); } catch (e) { Object.assign(MEM, savedMem); throw e; }
    const limit = Error.stackTraceLimit;
    Error.stackTraceLimit = 200;
    const done = (r) => (options.write ? r : { ...r, output });
    try {
      const value = main();
      return done({ status: 'ok', value, text: describe(value), type: typeName(value) });
    } catch (e) {
      if (e instanceof JyunoExit) return done({ status: 'ok', value: e.value, text: describe(e.value), type: typeName(e.value) });
      if (e instanceof GrammarSignal) return done({ status: 'grammar', message: e.message, line: e.line });
      const line = e instanceof JyunoThrown ? e.jyunoLine : errorLine(e);
      if (e && e.hostAbort) { e.jyunoLine = line; throw e; } // 출력 제한 등은 호스트가 처리 (오류 줄은 e.jyunoLine)
      if (e instanceof JyunoThrown) return done({ status: 'error', message: thrownMessage(e.value), line, exceptionType: null, thrown: e.value });
      if (e instanceof JyunoError) return done({ status: 'error', message: e.message, line, exceptionType: e.netType });
      if (e instanceof RangeError && /string length|array length|allocation failed/i.test(e.message)) return done({ status: 'error', message: 'Insufficient memory to continue the execution of the program.', line, exceptionType: 'OutOfMemoryException' });
      if (e instanceof RangeError && /call stack/i.test(e.message)) return done({ status: 'error', message: '함수 호출이 너무 깊습니다.', line, exceptionType: 'StackOverflow' });
      return done({ status: 'error', message: String((e && e.message) || e), line, exceptionType: (e && e.name) || 'Error' });
    } finally {
      Error.stackTraceLimit = limit;
      Object.assign(MEM, savedMem);
    }
  }
  // Node.js에서 직접 실행 (node 파일.js): 표준 입출력 사용
  function main() {
    const fs = require('fs');
    let pending = '';
    const flush = () => { if (pending) { fs.writeSync(1, pending); pending = ''; } };
    let buffer = Buffer.alloc(0), eof = false;
    const fill = () => {
      if (eof) return false;
      const chunk = Buffer.alloc(65536);
      for (;;) {
        try { const n = fs.readSync(0, chunk, 0, chunk.length, null); if (n === 0) { eof = true; return false; } buffer = Buffer.concat([buffer, chunk.subarray(0, n)]); return true; }
        catch (e) { if (e.code === 'EAGAIN') continue; if (e.code === 'EOF') { eof = true; return false; } throw e; }
      }
    };
    let text = '';
    const more = () => { flush(); if (!fill()) return false; const nl = buffer.lastIndexOf(10); const cut = nl < 0 ? (eof ? buffer.length : 0) : nl + 1; text += buffer.subarray(0, cut).toString('utf8'); buffer = buffer.subarray(cut); return true; };
    const reader = { readLine() { for (;;) { const i = text.search(/\r\n|\n|\r/); if (i >= 0) { const line = text.slice(0, i); text = text.slice(text[i] === '\r' && text[i + 1] === '\n' ? i + 2 : i + 1); return line; } if (!more()) { if (buffer.length) { text += buffer.toString('utf8'); buffer = Buffer.alloc(0); } if (!text) return null; const line = text; text = ''; return line; } } },
      read() { if (!text && !more() && !buffer.length) return -1; if (!text) { text = buffer.toString('utf8'); buffer = Buffer.alloc(0); } const c = text.charCodeAt(0); text = text.slice(1); return c; } };
    const r = run({
      write: (s) => { pending += s; if (pending.length > 65536) flush(); },
      readLine: () => reader.readLine(),
      read: () => reader.read(),
      clear: () => { flush(); fs.writeSync(1, '\x1b[2J\x1b[H'); },
      title: (t) => { flush(); fs.writeSync(1, `\x1b]0;${t}\x07`); },
    });
    flush();
    if (r.status === 'grammar') { process.stderr.write(`${meta.name}:${r.line + 1}: 문법 오류: ${r.message}\n`); process.exitCode = 1; }
    else if (r.status === 'error') { process.stderr.write(`${meta.name}${r.line >= 0 ? ':' + (r.line + 1) : ''}: 오류: ${r.message}\n`); process.exitCode = 1; }
    return r;
  }
  // 호스트 함수를 만들때 쓰는 런타임 (값 표현과 오류)
  const runtime = { JyunoError, JyunoThrown, JDouble, JList, JStruct, D, str, describe, typeName, tryInt, tryReal, truthy, newArray, newList, nullError };
  return { run, main, runtime, name: meta.name, lineCount: meta.lineCount };
}
