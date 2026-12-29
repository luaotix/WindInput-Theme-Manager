const units=['B','KiB','MiB','GiB','TiB'];

// 主题体积按整 KiB 向上取整，图片保留小数，存储统计省略末尾的零。
export function sizeParts(bytes,style='storage'){
  let unit=0;
  while(bytes>=1024&&unit<units.length-1){bytes/=1024;unit++;}
  if(style==='theme'&&unit===0){bytes/=1024;unit++;}
  let value;
  if(style==='theme'&&unit===1)value=String(Math.ceil(bytes));
  else if(style==='photo'&&unit===1)value=bytes.toFixed(1);
  else if(style==='storage'||unit===0)value=String(+bytes.toFixed(2));
  else value=bytes.toFixed(2);
  return [value,units[unit]];
}

export const formatBytes=(bytes,style)=>sizeParts(bytes,style).join(' ');
