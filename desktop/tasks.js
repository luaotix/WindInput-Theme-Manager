import { toast } from './dom.js';
import { send } from './host.js';

// busy 控制页面互斥。退出还要等独立写入，以及整批操作的回读和令牌清理。
export let busy=false;
export const uiTasks=(()=>{
  let activeWrites=0,activeBatch=false,close=null,after=null;
  function resume(){
    if(busy||activeWrites||activeBatch)return;
    const next=close||after;
    close=after=null;
    next?.();
  }
  async function write(task){
    activeWrites++;
    try{return await task();}
    finally{activeWrites--;resume();}
  }
  async function run(task,{readOnly=false,batch=false}={}){
    if(busy)return;
    busy=true;
    activeBatch=batch;
    try{
      if(readOnly)await task();
      else await write(task);
    }catch(err){toast(err.message,true);}
    finally{
      activeBatch=busy=false;
      resume();
    }
  }
  return {
    run,
    // 自动保存不占用整个工作区，但和显式保存一样需要在退出前等回执。
    savePreference(op,args){return write(()=>send(op,args));},
    runRead(task){return run(task,{readOnly:true});},
    runBatch(task){return run(task,{batch:true});},
    get activeWrites(){return activeWrites;},
    get activeBatch(){return activeBatch;},
    get closePending(){return !!close;},
    deferClose(action){
      if(close)return false;
      close=action;
      return true;
    },
    afterCurrent(action){after=action;}
  };
})();
const {run,runRead,runBatch,savePreference}=uiTasks;

export { run, runBatch, runRead, savePreference };
