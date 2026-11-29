// Sender slots: idle grey, sent blue, acked green, retransmitted amber.
// Receiver slots: expected grey, buffered purple, delivered green.
export const initialState = () => ({events:[], byId:new Map(), sender:{sf:0,sn:0,slots:new Map()}, receiver:{rn:0,slots:new Map()}, counters:{sent:0,retransmitted:0,dropped:0,corrupted:0,acked:0,delivered:0}, selected:null, maxSeq:0});
const kinds = new Set(['TransferStarted','PacketSent','PacketRetransmitted','AckReceived','AckSent','AckIgnored','TimerExpired','WindowSlid','PacketReceived','PacketBuffered','PacketDelivered','DuplicateDiscarded','ChecksumFailed','PacketIgnored','TransferCompleted','TransferFailed','ProxyForwarded','ProxyDropped','ProxyDuplicated','ProxyReordered','ProxyCorrupted']);
export function applyEvent(state, ev) {
  if (!ev || !kinds.has(ev.kind) || (ev.id != null && state.byId.has(ev.id))) return state;
  const events = [...state.events, ev].slice(-500), byId = new Map(state.byId);
  if (ev.id != null) byId.set(ev.id, true);
  if (byId.size > 1200) for (const id of [...byId.keys()].slice(0,byId.size-800)) byId.delete(id);
  const sender={...state.sender,slots:new Map(state.sender.slots)}, receiver={...state.receiver,slots:new Map(state.receiver.slots)}, counters={...state.counters};
  const seq=Number.isInteger(ev.seq)?ev.seq:null;
  switch(ev.kind){
    case 'PacketSent': counters.sent++; if(seq!==null)sender.slots.set(seq,'sent'); if(ev.windowStart!=null)sender.sf=ev.windowStart; if(ev.windowEnd!=null)sender.sn=ev.windowEnd; break;
    case 'PacketRetransmitted': counters.retransmitted++; if(seq!==null)sender.slots.set(seq,'retransmitted'); break;
    case 'AckReceived': counters.acked++; if(seq!==null)sender.slots.set(seq,'acked'); break;
    case 'WindowSlid': if(ev.node==='sender'&&ev.windowStart!=null){const space=2**Math.ceil(Math.log2(Math.max(8,state.maxSeq+1)));for(let n=sender.sf;n!==ev.windowStart;n=(n+1)%space)sender.slots.delete(n);sender.sf=ev.windowStart;if(ev.windowEnd!=null)sender.sn=ev.windowEnd;} if(ev.node==='receiver'&&ev.windowStart!=null)receiver.rn=ev.windowStart; break;
    case 'TimerExpired': if(seq!==null)sender.slots.set(seq,'timer'); break;
    case 'ProxyDropped': counters.dropped++; break;
    case 'ProxyCorrupted': counters.corrupted++; break;
    case 'PacketBuffered': if(seq!==null)receiver.slots.set(seq,'buffered'); break;
    case 'PacketDelivered': counters.delivered++; if(seq!==null)receiver.slots.set(seq,'delivered'); if(ev.windowStart!=null)receiver.rn=ev.windowStart; break;
  }
  if (ev.node==='receiver' && ev.windowStart!=null) receiver.rn=ev.windowStart;
  return {events,byId,sender,receiver,counters,selected:state.selected,maxSeq:Math.max(state.maxSeq,seq??0,ev.windowEnd??0)};
}
export function selectEvent(state,id){ return {...state,selected:state.events.find(e=>e.id===id)??null}; }
export function describeEvent(ev,events=[]){const n=ev.seq??'?';switch(ev.kind){case 'PacketBuffered':{const prior=events.filter(e=>e.node==='receiver'&&e.kind==='WindowSlid'&&e.id<ev.id).at(-1);return `Receiver buffered seq ${n}; still waiting for ${prior?.windowStart??0}.`;}case 'PacketDelivered':return `Receiver delivered seq ${n}.`;case 'TimerExpired':return `Sender timer expired for seq ${n}; retransmission may follow.`;case 'WindowSlid':return `${ev.node==='receiver'?'Receiver':'Sender'} window moved to ${ev.windowStart??'a new position'}.`;default:return `${ev.node??'Node'} ${ev.kind??'event'}${ev.seq==null?'':` for seq ${n}`}.`;}}
