/**
 * 农历术语提取脚本（一次性工具，用完即删）
 *
 * 从 lunar-typescript 扫 2024–2031 每一天，提取所有可能出现的术语，
 * 生成 src/locales/lunar-dict.ts。
 */
import { createRequire } from 'node:module';
import { writeFileSync } from 'node:fs';
import { resolve } from 'node:path';

const require = createRequire(import.meta.url);
const { Lunar } = require('lunar-typescript');

const sets = {
  yi: new Set(), ji: new Set(), ganzhi: new Set(), shengxiao: new Set(),
  nayin: new Set(), taishen: new Set(), jieqi: new Set(), pengzu: new Set(),
  lm: new Set(), ld: new Set(),
};

for (let y = 2024; y < 2032; y++) {
  for (let m = 1; m <= 12; m++) {
    for (let d = 1; d <= 31; d++) {
      let l;
      try { l = Lunar.fromDate(new Date(y, m - 1, d)); } catch { continue; }
      l.getDayYi().forEach((x) => sets.yi.add(x));
      l.getDayJi().forEach((x) => sets.ji.add(x));
      sets.ganzhi.add(l.getYearInGanZhi());
      sets.ganzhi.add(l.getMonthInGanZhiExact());
      sets.ganzhi.add(l.getDayInGanZhi());
      sets.shengxiao.add(l.getYearShengXiao());
      sets.nayin.add(l.getDayNaYin());
      sets.taishen.add(l.getDayPositionTai());
      if (l.getJieQi()) sets.jieqi.add(l.getJieQi());
      sets.pengzu.add(l.getPengZuGan());
      sets.pengzu.add(l.getPengZuZhi());
      sets.lm.add(l.getMonthInChinese());
      sets.ld.add(l.getDayInChinese());
    }
  }
}

/** 手工译文表（AI 提供的术语对照） */
const MAN = {
  '交易': 'Trade',
  '进人口': 'Adopt a child',
  '祭祀': 'Sacrifice',
  '沐浴': 'Bathe',
  '捕捉': 'Capture',
  '入殓': 'Prepare a burial',
  '除服': 'Mourning period ends',
  '成服': 'Wedding banquet',
  '安葬': 'Burial',
  '谢土': 'Earth offering',
  '启钻': 'Drill a grave',
  '修坟': 'Repair a tomb',
  '嫁娶': 'Wedding',
  '纳采': 'Betrothal',
  '订盟': 'Engagement',
  '造车器': 'Build a cart',
  '祈福': 'Pray for blessings',
  '造庙': 'Build a temple',
  '安香': 'Install incense',
  '出火': 'Move the firewood',
  '出行': 'Travel',
  '竖柱': 'Raise a pillar',
  '开仓': 'Open the granary',
  '掘井': 'Dig a well',
  '栽种': 'Plant',
  '牧养': 'Raise livestock',
  '开生坟': 'Open a grave',
  '移徙': 'Move house',
  '修造': 'Build and repair',
  '动土': 'Break ground',
  '破土': 'Break ground',
  '伐木': 'Cut timber',
  '作梁': 'Make a beam',
  '行丧': 'Carry a funeral',
  '斋醮': 'Ritual fasting',
  '入宅': 'Move into a house',
  '盖屋': 'Roof a house',
  '放水': 'Release water',
  '开路': 'Open a road',
  '造舟': 'Build a boat',
  '开池': 'Dig a pond',
  '开渠': 'Dig a ditch',
  '安床': 'Set the bed',
  '筑堤': 'Build a dike',
  '塞穴': 'Seal a hole',
  '补垣': 'Repair a wall',
  '扫舍': 'Sweep the house',
  '冠笄': 'Coming-of-age ceremony',
  '剃头': 'Cut hair',
  '纳畜': 'Raise animals',
  '置产': 'Acquire property',
  '出殡': 'Hold a funeral',
  '普安': 'Universal peace',
  '造仓': 'Build a granary',
  '词讼': 'Litigation',
  '造桥': 'Build a bridge',
  '出财': 'Spend money',
  '扫地': 'Sweep the ground',
  '作灶': 'Build a stove',
  '修渠': 'Repair the ditch',
  '结网': 'Set nets',
  '造屋': 'Build a house',
  '开市': 'Open the market',
  '出货财': 'Ship goods',
  '入学': 'Start school',
  '整手足甲': 'Trim nails',
  '甲子': 'Jiazi',
  '乙丑': 'Yichou',
  '丙寅': 'Bingyin',
  '丁卯': 'Dingmao',
  '戊辰': 'Wuchen',
  '己巳': 'Jisi',
  '庚午': 'Gengwu',
  '辛未': 'Xinwei',
  '壬申': 'Renshen',
  '癸酉': 'Guiyou',
  '甲戌': 'Jiaxu',
  '乙亥': 'Yihai',
  '丙子': 'Bingzi',
  '丁丑': 'Dingchou',
  '戊寅': 'Wuyin',
  '己卯': 'Jimao',
  '庚辰': 'Gengchen',
  '辛巳': 'Xinsi',
  '壬午': 'Renwu',
  '癸未': 'Guiwei',
  '甲申': 'Jiashen',
  '乙酉': 'Yiyou',
  '丙戌': 'Bingxu',
  '丁亥': 'Dinghai',
  '戊子': 'Wuzi',
  '己丑': 'Jichou',
  '庚寅': 'Gengyin',
  '辛卯': 'Xinmao',
  '壬辰': 'Renchen',
  '癸巳': 'Guisi',
  '甲午': 'Jiawu',
  '乙未': 'Yiwei',
  '丙申': 'Bingshen',
  '丁酉': 'Dingyou',
  '戊戌': 'Wuxu',
  '己亥': 'Jihai',
  '庚子': 'Gengzi',
  '辛丑': 'Xinchou',
  '壬寅': 'Renyin',
  '癸卯': 'Guimao',
  '甲辰': 'Jiachen',
  '乙巳': 'Yisi',
  '丙午': 'Bingwu',
  '丁未': 'Dingwei',
  '戊申': 'Wushen',
  '己酉': 'Jiyou',
  '庚戌': 'Gengxu',
  '辛亥': 'Xinhai',
  '壬子': 'Renzi',
  '癸丑': 'Guichou',
  '甲寅': 'Jiayin',
  '乙卯': 'Yimao',
  '丙辰': 'Bingchen',
  '丁巳': 'Dingsi',
  '戊午': 'Wuwu',
  '己未': 'Jiwei',
  '庚申': 'Genshen',
  '辛酉': 'Xinyou',
  '壬戌': 'Renxu',
  '癸亥': 'Guihai',
  '鼠': 'Rat',
  '牛': 'Ox',
  '虎': 'Tiger',
  '兔': 'Rabbit',
  '龙': 'Dragon',
  '蛇': 'Snake',
  '马': 'Horse',
  '羊': 'Goat',
  '猴': 'Monkey',
  '鸡': 'Rooster',
  '狗': 'Dog',
  '猪': 'Pig',
  '海中金': 'Metal in the Sea',
  '炉中火': 'Fire in the Furnace',
  '大林木': 'Great Forest Wood',
  '路旁土': 'Roadside Earth',
  '剑锋金': 'Sword-Edge Metal',
  '山头火': 'Fire on the Mountain',
  '涧下水': 'Water Under the Ravine',
  '城头土': 'City Wall Earth',
  '白蜡金': 'White Wax Metal',
  '杨柳木': 'Willow Wood',
  '泉中水': 'Spring Water',
  '屋上土': 'Earth on the Roof',
  '大溪水': 'Great Stream Water',
  '沙中金': 'Sand Metal',
  '天上火': 'Fire in the Sky',
  '石榴木': 'Pomegranate Wood',
  '大驿土': 'Post Station Earth',
  '金箔金': 'Gold Foil Metal',
  '覆灯火': 'Covered Lamp Fire',
  '天河水': 'Heavenly River Water',
  '钗钏金': 'Hairpin Metal',
  '桑柘木': 'Mulberry Wood',
  '沙中土': 'Sand Earth',
  '佛灯火': 'Buddha Lamp Fire',
  '霹雳火': 'Thunder Fire',
  '松柏木': 'Pine and Cypress Wood',
  '长流水': 'Long Flowing Water',
  '小寒': 'Minor Cold',
  '大寒': 'Major Cold',
  '立春': 'Start of Spring',
  '雨水': 'Rain Water',
  '惊蛰': 'Awakening of Insects',
  '春分': 'Spring Equinox',
  '清明': 'Pure Brightness',
  '谷雨': 'Grain Rain',
  '立夏': 'Start of Summer',
  '小满': 'Grain Buds',
  '芒种': 'Grain in Ear',
  '夏至': 'Summer Solstice',
  '小暑': 'Minor Heat',
  '大暑': 'Major Heat',
  '立秋': 'Start of Autumn',
  '处暑': 'End of Heat',
  '白露': 'White Dew',
  '秋分': 'Autumn Equinox',
  '寒露': 'Cold Dew',
  '霜降': 'Frost Descent',
  '立冬': 'Start of Winter',
  '小雪': 'Minor Snow',
  '大雪': 'Major Snow',
  '冬至': 'Winter Solstice',
  '占门': 'Door',
  '碓磨': 'Mill',
  '厕': 'Latrine',
  '厨灶': 'Kitchen Stove',
  '仓库': 'Granary',
  '房床': 'Bed',
  '栖': 'Perch',
  '大': 'Great',
  '门': 'Door',
  '炉': 'Stove',
  '床': 'Bed',
  '外': 'Outer',
  '房内': 'Indoor',
  '东': 'east',
  '南': 'south',
  '西': 'west',
  '北': 'north',
  '中': 'center',
  '东南': 'southeast',
  '西南': 'southwest',
  '东北': 'northeast',
  '西北': 'northwest',
  '正东': 'due east',
  '正南': 'due south',
  '正西': 'due west',
  '正北': 'due north',
  '大海水': 'Great Sea Water',
  '山下火': 'Fire at the Foot of the Mountain',
  '平地木': 'Plain Land Wood',
  '壁上土': 'Wall Earth',
  '理发': 'Cut hair',
  '理': 'Arrange',
  '娶': 'Marry',
  '嫁': 'Marry off',
  '解除': 'Dissolve',
  '招聘': 'Hire',
  '酬神': 'Reward the gods',
  '针灸': 'Acupuncture',
  '问名': 'Ask for the name',
  '雇佣': 'Hire',
  '雕刻': 'Carve',
  '馀事勿取': 'Do not pursue other matters',
  '诸事不宜': 'Nothing is auspicious today',
  '赴任': 'Take office',
  '起基': 'Lay foundations',
  '造畜稠': 'Build animal pens',
  '造船': 'Build a boat',
  '酉不会客醉坐颠狂': 'You: do not host guests, or drunk sitting leads to madness',
  // 彭祖百忌（干支句）
  甲不开仓财物耗散: 'Jia: do not open the granary, or wealth is wasted',
  子不问卜自惹祸殃: 'Zi: do not consult divination, or trouble invites itself',
  乙不栽植千株不长: 'Yi: do not plant, for a thousand saplings will not grow',
  丑不冠带主不还乡: 'Chou: do not wear ceremonial dress, or you will not return home',
  丙不修灶必见灾殃: 'Bing: do not repair the stove, or disaster will follow',
  寅不祭祀神鬼不尝: 'Yin: do not sacrifice, or the gods and spirits will not accept',
  丁不剃头头必生疮: 'Ding: do not cut hair, or sores will appear on the head',
  卯不穿井水泉不香: 'Mao: do not dig a well, or the water will not be sweet',
  戊不受田田主不祥: 'Wu: do not accept land, or the owner will meet misfortune',
  辰不哭泣必主重丧: 'Chen: do not weep, or heavy mourning will surely follow',
  己不破券二比并亡: 'Ji: do not break contracts, or two will die together',
  巳不远行财物伏藏: 'Si: do not travel far, or wealth will be hidden away',
  午不苫盖屋主更张: 'Wu: do not thatch the roof, or the owner must re-roof it',
  未不服药毒气入肠: 'Wei: do not take medicine, or poison enters the intestines',
  申不安床鬼祟入房: 'Shen: do not set the bed, or ghosts will enter the room',
  酉不会客醉坐颠狂: 'You: do not host guests, or drunk sitting leads to madness',
  戌不吃犬作怪上床: 'Xu: do not eat dog meat, or the bed will be troubled at night',
  亥不嫁娶不利新郎: 'Hai: do not marry, or the groom will be unlucky',
  子不问卜自惹祸殃: 'Zi: do not consult divination, or trouble invites itself',
  癸不词讼理弱敌强: 'Gui: do not litigate, for the weak lose to the strong',
  庚不经络织机虚张: 'Geng: do not handle looms, or the spinning will be idle',
  辛不合酱主人不尝: 'Xin: do not mix sauce, or the host will not taste it',
  午不苫盖屋主更张: 'Wu: do not thatch the roof, or the owner must re-roof it',
  未不服药毒气入肠: 'Wei: do not take medicine, or poison enters the intestines',
  壬不泱水更难提防: 'Ren: do not let in water, or the danger is harder to guard',
  戌不吃犬作怪上床: 'Xu: do not eat dog meat, or the bed will be troubled at night',
  亥不嫁娶不利新郎: 'Hai: do not marry, or the groom will be unlucky',
  // 宜 / 忌 其余
  上梁: 'Raise the beam', 乘船: 'Take a boat', 习艺: 'Learn a craft',
  会亲友: 'Meet relatives and friends', 修门: 'Repair the door',
  修饰垣墙: 'Repair and whitewash walls', 分居: 'Split the household',
  割蜜: 'Cut honey', 取渔: 'Fish', 合寿木: 'Prepare a coffin',
  合帐: 'Join the curtains', 合脊: 'Join the roof ridge',
  坏垣: 'Break a wall', 塑绘: 'Carve and paint', 归宁: 'Daughter visits parents',
  归岫: 'Return to the hills', 拆卸: 'Dismantle', 挂匾: 'Hang a plaque',
  探病: 'Visit the sick', 教牛马: 'Train oxen and horses', 断蚁: 'Cut off ants',
  无: 'None', 普渡: 'Universal salvation', 架马: 'Set up a horse frame',
  求医: 'Seek medical treatment', 求嗣: 'Pray for children', 治病: 'Treat illness',
  理发: 'Cut hair', 经络: 'Meridian', 畋猎: 'Hunt', 破屋: 'Break a house', 移柩: 'Move the coffin',
  立券: 'Sign a contract', 立碑: 'Erect a stele', 纳婿: 'Take a son-in-law',
  纳财: 'Receive wealth', 招聘: 'Hire', 酬神: 'Reward the gods',
  针灸: 'Acupuncture', 问名: 'Ask for the name', 雇佣: 'Hire',
  雕刻: 'Carve', 卸载: 'Unload', 造畜稠: 'Build animal pens',
  造船: 'Build a boat', 造桥: 'Build a bridge', 嫁娶: 'Wedding',
  解网: 'Remove the net', 络丝: 'Wind silk', 起基: 'Lay foundations',
  造仓: 'Build a granary', 造庙: 'Build a temple', 造车器: 'Build a cart',
  赴任: 'Take office', 诸事不宜: 'Nothing is auspicious today',
  馀事勿取: 'Do not pursue other matters', 归岫: 'Return to the hills',
  开光: 'Consecration', 定磉: 'Fix the stone base', 安门: 'Install the door',
  安机械: 'Install machinery', 安碓磑: 'Install the mill', 开厕: 'Build a latrine',
  开柱眼: 'Drill the post hole', 平治道涂: 'Level and repair the road',
  治: 'Treat', 拆卸: 'Dismantle', 解除: 'Dissolve', 裁衣: 'Cut clothes',
  补垣: 'Repair walls', 词讼: 'Litigation', 谢土: 'Earth offering',
  进人口: 'Adopt a child', 纳畜: 'Raise animals', 纳采: 'Betrothal',
  订盟: 'Engagement', 结网: 'Set nets', 置产: 'Acquire property',
  行丧: 'Carry a funeral', 入殓: 'Prepare a burial', 冠笄: 'Coming-of-age ceremony',
  出货财: 'Ship goods', 出火: 'Move the firewood', 出行: 'Travel',
  动土: 'Break ground', 沐浴: 'Bathe', 牧养: 'Raise livestock',
  捕捉: 'Capture', 嫁娶: 'Wedding', 安床: 'Set the bed', 安葬: 'Burial',
  安香: 'Install incense', 塞穴: 'Seal a hole', 启钻: 'Drill a grave',
  扫舍: 'Sweep the house', 入学: 'Start school', 入宅: 'Move into a house',
  修坟: 'Repair a tomb', 修造: 'Build and repair', 伐木: 'Cut timber',
  作梁: 'Make a beam', 作灶: 'Build a stove', 栽种: 'Plant', 开仓: 'Open the granary',
  开市: 'Open the market', 开池: 'Dig a pond', 开渠: 'Dig a ditch',
  开生坟: 'Open a grave', 交易: 'Trade', 盖屋: 'Roof a house',
  破土: 'Break ground', 祈福: 'Pray for blessings', 祭祀: 'Sacrifice',
  移徙: 'Move house', 竖柱: 'Raise a pillar', 筑堤: 'Build a dike',
  斋醮: 'Ritual fasting', 造车器: 'Build a cart', 修理: 'Repair',
  祈: 'Pray', 探: 'Explore', 娶: 'Marry', 嫁: 'Marry off',
  解除: 'Dissolve', 祈福: 'Pray for blessings', 登门: 'Visit a household',
  嫁娶: 'Wedding', 遗失: 'Lost item', 补垣: 'Repair walls',
};

/** 农历月名 → 英文月份名 */
const LM_EN = {
  正: 'First', 二: 'Second', 三: 'Third', 四: 'Fourth', 五: 'Fifth',
  六: 'Sixth', 七: 'Seventh', 八: 'Eighth', 九: 'Ninth', 十: 'Tenth',
  冬: 'Winter', 腊: 'Twelfth',
};

/** 农历日名 → 英文序数 */
const LD_EN = {
  初一: '1st', 初二: '2nd', 初三: '3rd', 初四: '4th', 初五: '5th',
  初六: '6th', 初七: '7th', 初八: '8th', 初九: '9th', 初十: '10th',
  十一: '11th', 十二: '12th', 十三: '13th', 十四: '14th', 十五: '15th',
  十六: '16th', 十七: '17th', 十八: '18th', 十九: '19th', 二十: '20th',
  廿一: '21st', 廿二: '22nd', 廿三: '23rd', 廿四: '24th', 廿五: '25th',
  廿六: '26th', 廿七: '27th', 廿八: '28th', 廿九: '29th', 三十: '30th',
};

const dict = {};
const missing = [];

// 宜 / 忌
for (const t of [...sets.yi, ...sets.ji]) {
  if (MAN[t]) dict[t] = MAN[t];
  else missing.push(t);
}
// 干支 / 生肖 / 五行 / 节气
for (const t of [...sets.ganzhi, ...sets.shengxiao, ...sets.nayin, ...sets.jieqi]) {
  if (MAN[t]) dict[t] = MAN[t];
  else missing.push(t);
}
// 彭祖百忌
for (const t of sets.pengzu) {
  if (MAN[t]) dict[t] = MAN[t];
  else missing.push(t);
}
/**
 * 值神词条按规则组合生成。
 * 🔴 值神是两段式：「占门碓 外东南」= 场所 + 方位。
 *    场所本身是「前缀(占/碓磨/厨灶/仓库/房床) + 后缀(门/厕/床/栖/炉/碓)」，
 *    共 5×6=30 种；方位 13 种。手工枚举 60 条易漏 —— 这里按规则生成。
 */
/**
 * 值神场所词 = 前缀 + 1 个后缀字。
 * 🔴 前缀有 8 种（占门/占碓/占大/占房/碓磨/厨灶/仓库/房床），
 *    后缀有 7 种（门/厕/床/栖/炉/碓/磨）—— 用**最长前缀匹配**拆，
 *    不能按固定长度切（'占门碓' 前缀是 '占门'，'占房床' 前缀是 '占房'）。
 */
const TAISHEN_PREFIX = {
  占门: 'Door', 占碓: 'Mill', 占大: 'Great', 占房: 'Room',
  碓磨: 'Mill', 厨灶: 'Kitchen Stove', 仓库: 'Granary', 房床: 'Bed',
};
const TAISHEN_SUFFIX = {
  门: 'Door', 厕: 'Latrine', 床: 'Bed', 栖: 'Perch',
  炉: 'Stove', 碓: 'Mill', 磨: 'Mill',
};
const DIRECTION = {
  外东南: 'outer southeast', 外正南: 'outer due south', 外西南: 'outer southwest',
  外正西: 'outer due west', 外西北: 'outer northwest', 外东北: 'outer northeast',
  外正东: 'outer due east', 外正北: 'outer due north',
  房内东: 'indoor east', 房内南: 'indoor south', 房内中: 'indoor center',
  房内北: 'indoor north', 房内西: 'indoor west',
};
for (const t of sets.taishen) {
  const [place, dir] = t.split(/\s+/);
  // 最长前缀匹配拆出「前缀 + 后缀字」
  let pEn = null;
  let suffixChar = '';
  for (const len of [2, 1]) {
    const pre = place.slice(0, len);
    if (TAISHEN_PREFIX[pre]) {
      pEn = TAISHEN_PREFIX[pre];
      suffixChar = place.slice(len);
      break;
    }
  }
  const sEn = TAISHEN_SUFFIX[suffixChar];
  const dEn = DIRECTION[dir];
  if (pEn && sEn && dEn) dict[t] = `${pEn} ${sEn} — ${dEn}`;
  else missing.push(t);
}
// 农历月（含闰月前缀）
for (const t of sets.lm) {
  if (t.startsWith('闰')) {
    const base = t.slice(1);
    if (LM_EN[base]) dict[t] = `Leap ${LM_EN[base]}`;
    else missing.push(t);
  } else if (LM_EN[t]) dict[t] = LM_EN[t];
  else missing.push(t);
}
// 农历日
for (const t of sets.ld) {
  if (LD_EN[t]) dict[t] = LD_EN[t];
  else missing.push(t);
}

console.log('词条数:', Object.keys(dict).length);
console.log('未覆盖:', missing.length, JSON.stringify([...new Set(missing)].slice(0, 30)));

// 生成 TS 文件
const lines = Object.entries(dict).map(([k, v]) => `  ${JSON.stringify(k)}: ${JSON.stringify(v)},`);
const out = `/**
 * 农历 / 黄历术语对照表（中文 → English）。
 *
 * 🔴 为什么单独一个文件：
 *    \`lunar-typescript\` 只输出中文，且**没有英文 API**。日历页的
 *    「宜 / 忌 / 干支 / 生肖 / 五行 / 值神 / 节气 / 彭祖百忌 / 农历月日」
 *    全是这个库生成的术语，词典级 DOM 翻译治不了它们：
 *      · 列表项是**拼接后**才上屏（\`lunar.getDayYi().join(' ')\`）→ 整句匹配必然失败；
 *      · 术语集合是**有限且固定**的，可以完整枚举。
 *    所以在**数据源层**逐术语翻译，而不是等 DOM 引擎去猜。
 *
 * 术语集由 \`tools/extract-lunar-terms.mjs\` 扫 2024–2031 每天提取。
 * 🔴 改动时请重新跑提取脚本，不要手工增删 —— 手工容易漏键或写重键（TS1117）。
 */
export default {
${lines.join('\n')}
}
`;
writeFileSync(resolve('src/locales/lunar-dict.ts'), out, 'utf8');
console.log('已生成 src/locales/lunar-dict.ts');
