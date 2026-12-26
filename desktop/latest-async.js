// 调用方先使旧校验失效，再决定本次输入是否足以发起新校验。
// 同一个控件只接收最近一次结果。需要分步读取时，每次 await 后都可复查。
export function createLatestAsync(element,delay){
  let timer,revision=0;
  function cancel(){
    clearTimeout(timer);
    revision++;
  }
  function begin(){
    cancel();
    const ticket=revision;
    return ()=>ticket===revision&&element.isConnected;
  }
  function schedule(task){
    const current=begin();
    timer=setTimeout(()=>{if(current())task(current);},delay);
  }
  return {cancel,begin,schedule};
}
