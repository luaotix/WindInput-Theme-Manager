// 正数 id 对应一次请求，窗口通知不占用编号。
export function createHostBridge(webview,{shutdownError,expirePreviews}){
  const pending=new Map(),listeners=new Set();
  let nextId=crypto.getRandomValues(new Uint32Array(1))[0]%1700000000;
  let stopped=false;
  const cancelled=()=>Object.assign(new Error('窗口正在关闭或后台已停止，操作已取消。'),{code:'cancelled'});

  function finish(id,error,value){
    const request=pending.get(id);
    if(!request)return;
    pending.delete(id);
    if(error)request.reject(error);
    else request.resolve(value);
  }
  // Only the end of the document or a stopped backend is final. A shutdown
  // attempt may still be cancelled, in which case new requests must work.
  function disconnect(){
    stopped=true;
    for(const id of pending.keys())finish(id,cancelled());
  }
  function send(op,args={},files=null,onFrame=null){
    return new Promise((resolve,reject)=>{
      if(stopped)return reject(cancelled());
      const id=++nextId;
      pending.set(id,{resolve,reject,onFrame});
      try{
        if(files)webview.postMessageWithAdditionalObjects({id,op,args},files);
        else webview.postMessage({id,op,args});
      }catch(error){finish(id,error);}
    });
  }
  webview.addEventListener('message',({data:message})=>{
    if(stopped||!message)return;
    if(message.backendStopped)return disconnect();
    if(message.shutdownError)return shutdownError(message.shutdownError);
    const {id}=message,request=pending.get(id);
    // 重载前的旧回包和重复结果不能再改动词库版本等页面状态。
    if(id>0&&!request)return;
    try{
      if(message.expiredPreviews?.length)expirePreviews(message.expiredPreviews);
      if(request){
        if(message.error!=null)finish(id,Object.assign(new Error(message.error),{code:message.code}));
        else if(request.onFrame&&'frame' in message)return request.onFrame(message.index,message.frame);
        else finish(id,null,message.data);
      }
    }catch(error){
      if(!request)throw error;
      finish(id,error);
      return;
    }
    for(const handle of listeners){
      try{handle(message);}
      catch(error){console.error(error);}
    }
  });
  return {
    send,disconnect,
    onMessage(handle){listeners.add(handle);return ()=>listeners.delete(handle);},
    notify(message){if(!stopped)webview.postMessage(message);},
    get canSendFiles(){return !!webview.postMessageWithAdditionalObjects;},
    get pendingCount(){return pending.size;}
  };
}
