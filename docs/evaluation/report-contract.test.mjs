// 合成数据与内存契约。运行 node --test docs/evaluation/report-contract.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';

function fixture() {
  return new Map([
    ['merchant', {
      tenant_id: 'A', shops: ['东', '西', '南', '北'],
      members: new Map([
        ['甲', { role: 'admin', canExport: false, scope: 'ALL' }],
        ['乙', { role: 'editor', canExport: true, scope: 'SET', shops: ['东'] }],
        ['丙', { role: 'viewer', canExport: false, scope: 'NONE' }],
      ]),
    }],
    ['internal', {
      approved: ['华东'],
      members: new Map([['甲', { role: 'viewer', canExport: false }]]),
    }],
  ]);
}

// 订单金额单位为分，每行一单。组合支付的各笔流水不参与订单粒度的聚合。
const orders = [
  { tenant: 'A', shop: '东', amount: 1000, payments: [700, 300] },
  { tenant: 'A', shop: '西', amount: 2000, payments: [2000] },
  { tenant: 'A', shop: '西', amount: 3000, payments: [3000] },
  { tenant: 'A', shop: '南', amount: 0, total_refund_orders: 1, total_whole_refund_orders: 1 },
  { tenant: 'B', shop: '东', amount: 9000, payments: [9000] },
];
// 内部数据源在上游已按批准的区域汇总，不暴露商户名单和订单。
const summaries = [{ region: '华东', activeMerchants: 4 }, { region: '华南', activeMerchants: 1 }];
const sales = { workspace: 'merchant', report: 'sales' };
const overview = { workspace: 'internal', report: 'summary' };

function requireAccess(condition) {
  if (!condition) throw new Error('拒绝访问');
}

function checkReport(db, user, req) {
  const ws = db.get(req.workspace);
  const member = ws?.members.get(user);
  requireAccess(['admin', 'editor', 'viewer'].includes(member?.role));
  requireAccess(member.canView !== false);
  requireAccess(!Object.hasOwn(req, 'tenant_id')); // 租户只能由服务端工作区决定
  if (req.workspace === 'internal') {
    requireAccess(req.report === 'summary' && !Object.hasOwn(req, 'shops'));
  } else {
    requireAccess(req.workspace === 'merchant' && req.report === 'sales' && ws.tenant_id?.trim());
  }
  return { ws, member };
}

function authorize(db, user, req, action = 'read') {
  const { ws, member } = checkReport(db, user, req);
  if (req.workspace === 'internal') {
    requireAccess(action === 'read');
    requireAccess(Array.isArray(ws.approved) && ws.approved.length > 0);
    return { approved: ws.approved };
  }
  requireAccess(action === 'read' || (action === 'export' && member.canExport === true));
  requireAccess(member.scope === 'ALL' || member.scope === 'SET');
  const allowed = member.scope === 'ALL' ? ws.shops : member.shops;
  requireAccess(Array.isArray(allowed) && allowed.length > 0 && allowed.every(s => ws.shops.includes(s)));
  const shops = Object.hasOwn(req, 'shops') ? req.shops : allowed;
  requireAccess(Array.isArray(shops) && shops.length > 0 && shops.every(s => allowed.includes(s)));
  return { tenant: ws.tenant_id, shops, role: member.role };
}

// 只按上游已确认的统计字段核算，不从退款次数猜测订单数。
function orderCount(rows, type = 'shop') {
  const key = type === 'nextDay' ? 'total_whole_refund_orders' : 'total_refund_orders';
  return rows.reduce((sum, row) => sum + (row.total_orders ?? 1) - (row[key] ?? 0), 0);
}

function query(db, user, req) {
  const access = authorize(db, user, req);
  if (access.approved) return summaries.filter(row => access.approved.includes(row.region));
  const rows = orders.filter(row => row.tenant === access.tenant && access.shops.includes(row.shop));
  const amount = rows.reduce((sum, row) => sum + row.amount, 0);
  const count = orderCount(rows);
  return { amount, count, average: count ? Math.round(amount / count) : 0,
    noValidOrders: count === 0, empty: rows.length === 0 };
}

// 新建导出时核对操作和取数范围。下载已生成的文件只核对归属及报表查看权限。
function prepareExport(db, user, request) {
  const req = structuredClone(request);
  const { tenant } = authorize(db, user, req, 'export');
  const file = query(db, user, req);
  return function download(caller) {
    requireAccess(caller === user);
    const { ws } = checkReport(db, caller, req);
    requireAccess(ws.tenant_id === tenant);
    return structuredClone(file);
  };
}

test('同一人在两个工作区角色独立，内部仅能读取批准的商户汇总', () => {
  const db = fixture();
  assert.equal(authorize(db, '甲', sales).role, 'admin');
  assert.equal(db.get('internal').members.get('甲').role, 'viewer');
  assert.deepEqual(query(db, '甲', overview), [{ region: '华东', activeMerchants: 4 }]);
  assert.throws(() => query(db, '乙', overview), /拒绝访问/);
  assert.throws(() => query(db, '甲', { ...overview, report: 'sales' }), /拒绝访问/);
  assert.throws(() => prepareExport(db, '甲', overview), /拒绝访问/);
});

test('商户租户固定，指定其他租户、越权混选或空选择均整单拒绝', () => {
  const db = fixture();
  for (const filter of [{ tenant_id: 'B' }, { shops: ['东', '西'] }, { shops: [] }, { shops: null }]) {
    assert.throws(() => query(db, '乙', { ...sales, ...filter }), /拒绝访问/);
  }
  assert.throws(() => query(db, '甲', { ...sales, shops: ['未知'] }), /拒绝访问/);
  assert.throws(() => query(db, '未知', sales), /拒绝访问/);
});

test('无授权、未知范围、空授权集或未知角色均默认拒绝', () => {
  const db = fixture();
  const members = db.get('merchant').members;
  assert.throws(() => query(db, '丙', sales), /拒绝访问/);
  for (const scope of ['UNKNOWN', undefined, 'SET']) {
    members.set('丙', { role: 'viewer', scope, shops: [] });
    assert.throws(() => query(db, '丙', sales), /拒绝访问/);
  }
  members.set('丙', { role: 'unknown', scope: 'ALL' });
  assert.throws(() => query(db, '丙', sales), /拒绝访问/);
});

test('数据范围改变后仍可下载原快照，重新取数使用当前范围', () => {
  const db = fixture();
  const member = db.get('merchant').members.get('乙');
  member.shops = ['东', '西'];
  const download = prepareExport(db, '乙', sales);
  assert.equal(download('乙').amount, 6000);

  member.shops = ['东'];
  assert.equal(download('乙').amount, 6000);
  assert.equal(query(db, '乙', sales).amount, 1000);
  member.scope = 'NONE';
  member.canExport = false;
  assert.throws(() => query(db, '乙', sales), /拒绝访问/);
  assert.equal(download('乙').amount, 6000);
});

test('已生成的个人导出仍须验证领取者、租户归属和报表查看权限', () => {
  const db = fixture();
  assert.throws(() => prepareExport(db, '甲', sales), /拒绝访问/);
  const download = prepareExport(db, '乙', sales);
  assert.throws(() => download('甲'), /拒绝访问/);
  const ws = db.get('merchant');
  delete ws.tenant_id;
  assert.throws(() => download('乙'), /拒绝访问/);
  ws.tenant_id = 'B';
  assert.throws(() => download('乙'), /拒绝访问/);
  ws.tenant_id = 'A';
  ws.members.get('乙').canView = false;
  assert.throws(() => download('乙'), /拒绝访问/);
  ws.members.delete('乙');
  assert.throws(() => download('乙'), /拒绝访问/);
});

test('组合支付只算一单，跨店客单价按总金额除以净客单量，同名异租户门店不混入', () => {
  const db = fixture();
  assert.equal(query(db, '乙', sales).count, 1);
  assert.deepEqual(query(db, '甲', sales),
    { amount: 6000, count: 3, average: 2000, noValidOrders: false, empty: false });
});

test('全退与空数据均按旧口径返回零客单价并标记无有效单，保留空数据差异', () => {
  const db = fixture();
  for (const shop of ['南', '北']) {
    assert.deepEqual(query(db, '甲', { ...sales, shops: [shop] }),
      { amount: 0, count: 0, average: 0, noValidOrders: true, empty: shop === '北' });
  }
});

test('退款字段按业务定义分别使用，部分退款与整单退款的分母不能互换', () => {
  const daily = [{ total_orders: 10, total_refund_orders: 3, total_whole_refund_orders: 1 }];
  assert.equal(orderCount(daily), 7);
  assert.equal(orderCount(daily, 'nextDay'), 9);
});
