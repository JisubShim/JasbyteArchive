// Each form owns a single retry identity for its most recent submitted payload.
export function submission() {
  let previous = '', requestId = '';
  return (payload:object) => {
    const serialized = JSON.stringify(payload);
    if (serialized !== previous) {
      previous = serialized;
      requestId = crypto.randomUUID();
    }
    return JSON.stringify({...payload,request_id:requestId});
  };
}
