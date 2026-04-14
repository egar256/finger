using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Fleck;
using libzkfpcsharp;
using Newtonsoft.Json;

namespace ZKTecoWebBridge
{
    public class TemplateEntry
    {
        public int Fid { get; set; }
        public string EmpleadoId { get; set; }
        public byte[] Template { get; set; }
        public int TemplateSize { get; set; }
    }

    public class BiotraCore
    {
        // --- SDK HANDLES ---
        private IntPtr mDevHandle = IntPtr.Zero;
        private IntPtr mDBHandle = IntPtr.Zero;

        // --- ESTADO DEL LECTOR ---
        private bool bIsTimeToDie = false;
        private bool IsRegister = false;
        private bool bIdentify = true;
        private byte[] FPBuffer;
        private int mfpWidth = 0;
        private int mfpHeight = 0;

        // --- BUFFER DE CAPTURA ---
        private byte[] CapTmp = new byte[2048];
        private int cbCapTmp = 2048;

        // --- REGISTRO EN 3 CAPTURAS ---
        private const int REGISTER_FINGER_COUNT = 3;
        private int RegisterCount = 0;
        private byte[][] RegTmps = new byte[3][];
        private byte[] RegTmp = new byte[2048];
        private int cbRegTmp = 0;

        // --- EMPLEADO EN REGISTRO ---
        private string currentRegisteringUserId = "";
        private int nextFid = 1;

        // --- MAPA FID → EmpleadoId ---
        private List<TemplateEntry> templateEntries = new List<TemplateEntry>();

        // --- WEBSOCKET ---
        private WebSocketServer server;
        private IWebSocketConnection activeSocket = null;

        // --- HTTP CLIENT (marcajes) ---
        private static readonly HttpClient httpClient = new HttpClient();
        private const string PUNCH_API_URL = "http://72.62.97.226/api/biometric/punch";
        private const string PUNCH_API_KEY = "BioHRM2024!";

        // --- EVENTO DE LOG ---
        public event Action<string> OnLog;

        private void Log(string text)
        {
            OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] {text}");
        }

        // =============================================
        // START / STOP
        // =============================================
        public void Start()
        {
            for (int i = 0; i < REGISTER_FINGER_COUNT; i++)
                RegTmps[i] = new byte[2048];

            StartWebSocketServer();
        }

        public void Stop()
        {
            bIsTimeToDie = true;
            Thread.Sleep(500);

            if (mDevHandle != IntPtr.Zero)
            {
                zkfp2.CloseDevice(mDevHandle);
                mDevHandle = IntPtr.Zero;
            }

            if (mDBHandle != IntPtr.Zero)
            {
                zkfp2.DBFree(mDBHandle);
                mDBHandle = IntPtr.Zero;
            }

            zkfp2.Terminate();
            server?.Dispose();
        }

        // =============================================
        // WEBSOCKET SERVER
        // =============================================
        private void StartWebSocketServer()
        {
            try
            {
                server = new WebSocketServer("ws://0.0.0.0:8080");
                server.Start(socket =>
                {
                    socket.OnOpen = () =>
                    {
                        activeSocket = socket;
                        Log("✅ App web conectada al puente biométrico.");
                        if (mDevHandle != IntPtr.Zero)
                            SendToWeb(new { @event = "device_connected" });
                        else
                            SendToWeb(new { @event = "device_disconnected", message = "Lector no inicializado." });
                    };

                    socket.OnClose = () =>
                    {
                        activeSocket = null;
                        Log("⚠️ App web desconectada.");
                    };

                    socket.OnMessage = message =>
                    {
                        try
                        {
                            dynamic data = JsonConvert.DeserializeObject(message);
                            string action = (string)data.action;

                            switch (action)
                            {
                                case "init_device":
                                    InitDevice();
                                    break;
                                case "start_register":
                                    string empleadoId = (string)data.empleadoId;
                                    StartRegistration(empleadoId);
                                    break;
                                case "start_verify":
                                    StartVerification();
                                    break;
                                case "cancel":
                                    CancelOperation();
                                    break;
                                case "load_templates":
                                    LoadTemplatesFromWeb(data);
                                    break;
                            }
                        }
                        catch (Exception ex)
                        {
                            Log("❌ Error parseando mensaje: " + ex.Message);
                        }
                    };
                });

                Log("🚀 Servidor WebSocket iniciado en ws://localhost:8080");
            }
            catch (Exception ex)
            {
                Log("Error iniciando WebSocket: " + ex.Message);
            }
        }

        private void SendToWeb(object data)
        {
            if (activeSocket != null && activeSocket.IsAvailable)
            {
                try
                {
                    activeSocket.Send(JsonConvert.SerializeObject(data));
                }
                catch (Exception ex)
                {
                    Log("Error enviando a web: " + ex.Message);
                }
            }
        }

        // =============================================
        // INICIALIZACIÓN DEL DISPOSITIVO
        // =============================================
        public void InitDevice()
        {
            if (mDevHandle != IntPtr.Zero)
            {
                Log("ℹ️ El lector ya está conectado.");
                SendToWeb(new { @event = "device_connected" });
                return;
            }

            int ret = zkfp2.Init();
            if (ret == zkfperrdef.ZKFP_ERR_OK)
            {
                int nCount = zkfp2.GetDeviceCount();
                if (nCount > 0)
                {
                    Log($"✅ Se encontraron {nCount} lector(es). Conectando...");
                    ConnectDevice();
                }
                else
                {
                    zkfp2.Terminate();
                    Log("❌ No hay lectores USB conectados.");
                    SendToWeb(new { @event = "error", message = "No se encontraron lectores USB ZKTeco." });
                }
            }
            else
            {
                Log("❌ Fallo al inicializar SDK. Código: " + ret);
                SendToWeb(new { @event = "error", message = "Error al inicializar SDK. Código: " + ret });
            }
        }

        private void ConnectDevice()
        {
            mDevHandle = zkfp2.OpenDevice(0);
            if (mDevHandle == IntPtr.Zero)
            {
                Log("❌ No se pudo abrir el dispositivo.");
                SendToWeb(new { @event = "error", message = "No se pudo abrir el lector ZKTeco." });
                return;
            }

            mDBHandle = zkfp2.DBInit();
            if (mDBHandle == IntPtr.Zero)
            {
                Log("❌ No se pudo inicializar la base de templates.");
                zkfp2.CloseDevice(mDevHandle);
                mDevHandle = IntPtr.Zero;
                SendToWeb(new { @event = "error", message = "Error inicializando motor biométrico." });
                return;
            }

            byte[] paramValue = new byte[4];
            int size = 4;
            zkfp2.GetParameters(mDevHandle, 1, paramValue, ref size);
            zkfp2.ByteArray2Int(paramValue, ref mfpWidth);
            size = 4;
            zkfp2.GetParameters(mDevHandle, 2, paramValue, ref size);
            zkfp2.ByteArray2Int(paramValue, ref mfpHeight);
            FPBuffer = new byte[mfpWidth * mfpHeight];

            Thread captureThread = new Thread(DoCapture);
            captureThread.IsBackground = true;
            captureThread.Start();
            bIsTimeToDie = false;

            Log($"✅ Lector ZKTeco conectado. Sensor: {mfpWidth}x{mfpHeight}px");
            SendToWeb(new { @event = "device_connected" });
            StartVerification();
            SendToWeb(new { @event = "request_templates" });
        }

        // =============================================
        // HILO DE CAPTURA CONTINUA
        // =============================================
        private void DoCapture()
        {
            while (!bIsTimeToDie)
            {
                cbCapTmp = 2048;
                int ret = zkfp2.AcquireFingerprint(mDevHandle, FPBuffer, CapTmp, ref cbCapTmp);
                if (ret == zkfp.ZKFP_ERR_OK)
                {
                    OnFingerprintCaptured();
                }
                Thread.Sleep(100);
            }
        }

        private void OnFingerprintCaptured()
        {
            SendToWeb(new { @event = "finger_detected" });

            if (IsRegister)
                ProcessRegistration();
            else if (bIdentify)
                ProcessVerification();
        }

        // =============================================
        // REGISTRO DE HUELLA (3 CAPTURAS)
        // =============================================
        public void StartRegistration(string empleadoId)
        {
            if (mDevHandle == IntPtr.Zero)
            {
                SendToWeb(new { @event = "error", message = "El lector no está conectado." });
                return;
            }

            bool alreadyRegistered = templateEntries.Any(t => t.EmpleadoId == empleadoId);
            if (alreadyRegistered)
            {
                var existing = templateEntries.Where(t => t.EmpleadoId == empleadoId).ToList();
                foreach (var entry in existing)
                {
                    zkfp2.DBDel(mDBHandle, entry.Fid);
                    templateEntries.Remove(entry);
                    Log($"ℹ️ Huella anterior del empleado {empleadoId} eliminada para re-registro.");
                }
            }

            currentRegisteringUserId = empleadoId;
            IsRegister = true;
            bIdentify = false;
            RegisterCount = 0;
            cbRegTmp = 0;

            Log($"📋 Iniciando registro para empleado ID: {empleadoId}. Presione el dedo {REGISTER_FINGER_COUNT} veces.");
            SendToWeb(new
            {
                @event = "register_started",
                empleadoId,
                totalCaptures = REGISTER_FINGER_COUNT,
                currentCapture = 0,
                message = $"Coloque el dedo en el lector ({REGISTER_FINGER_COUNT} veces)."
            });
        }

        private void ProcessRegistration()
        {
            int existingFid = 0, score = 0;
            int ret = zkfp2.DBIdentify(mDBHandle, CapTmp, ref existingFid, ref score);
            if (ret == zkfp.ZKFP_ERR_OK)
            {
                var existingEntry = templateEntries.FirstOrDefault(t => t.Fid == existingFid);
                if (existingEntry != null && existingEntry.EmpleadoId != currentRegisteringUserId)
                {
                    Log($"⚠️ Esta huella ya está registrada para otro empleado (ID: {existingEntry.EmpleadoId}).");
                    SendToWeb(new
                    {
                        @event = "register_error",
                        message = "Esta huella ya está registrada para otro colaborador. Use un dedo diferente."
                    });
                    return;
                }
            }

            if (RegisterCount > 0)
            {
                int matchScore = zkfp2.DBMatch(mDBHandle, CapTmp, RegTmps[RegisterCount - 1]);
                if (matchScore <= 0)
                {
                    Log("⚠️ Las huellas no coinciden. Por favor use el mismo dedo.");
                    SendToWeb(new
                    {
                        @event = "register_error",
                        message = $"Las huellas no coinciden. Use el mismo dedo. (Captura {RegisterCount}/{REGISTER_FINGER_COUNT})"
                    });
                    return;
                }
            }

            Array.Copy(CapTmp, RegTmps[RegisterCount], cbCapTmp);
            RegisterCount++;

            Log($"✅ Captura {RegisterCount}/{REGISTER_FINGER_COUNT} exitosa.");
            SendToWeb(new
            {
                @event = "register_progress",
                currentCapture = RegisterCount,
                totalCaptures = REGISTER_FINGER_COUNT,
                message = RegisterCount < REGISTER_FINGER_COUNT
                    ? $"Captura {RegisterCount} de {REGISTER_FINGER_COUNT} OK. Levante y vuelva a colocar el mismo dedo."
                    : "Última captura registrada. Procesando..."
            });

            if (RegisterCount >= REGISTER_FINGER_COUNT)
            {
                ret = zkfp2.DBMerge(mDBHandle, RegTmps[0], RegTmps[1], RegTmps[2], RegTmp, ref cbRegTmp);
                if (ret != zkfp.ZKFP_ERR_OK)
                {
                    RegisterCount = 0;
                    Log("❌ Error al fusionar las huellas. Intente nuevamente.");
                    SendToWeb(new
                    {
                        @event = "register_error",
                        message = "Error al procesar las huellas. Por favor intente el registro nuevamente."
                    });
                    return;
                }

                int assignedFid = nextFid++;
                ret = zkfp2.DBAdd(mDBHandle, assignedFid, RegTmp);
                if (ret != zkfp.ZKFP_ERR_OK)
                {
                    Log("❌ Error al agregar al motor biométrico. Código: " + ret);
                    SendToWeb(new
                    {
                        @event = "register_error",
                        message = "Error interno del motor biométrico. Código: " + ret
                    });
                    return;
                }

                byte[] savedTemplate = new byte[cbRegTmp];
                Array.Copy(RegTmp, savedTemplate, cbRegTmp);
                templateEntries.Add(new TemplateEntry
                {
                    Fid = assignedFid,
                    EmpleadoId = currentRegisteringUserId,
                    Template = savedTemplate,
                    TemplateSize = cbRegTmp
                });

                string templateBase64 = Convert.ToBase64String(RegTmp, 0, cbRegTmp);
                RegisterCount = 0;
                IsRegister = false;
                bIdentify = true;

                Log($"🎉 Registro exitoso. Empleado: {currentRegisteringUserId}, FID: {assignedFid}");
                SendToWeb(new
                {
                    @event = "register_success",
                    empleadoId = currentRegisteringUserId,
                    fid = assignedFid,
                    templateB64 = templateBase64,
                    message = "Huella registrada exitosamente. Por favor guarde los datos."
                });
            }
        }

        // =============================================
        // VERIFICACIÓN / IDENTIFICACIÓN 1:N
        // =============================================
        public void StartVerification()
        {
            if (mDevHandle == IntPtr.Zero) return;
            IsRegister = false;
            bIdentify = true;
            Log("👁️ Modo verificación activo. Esperando huella...");
        }

        private void ProcessVerification()
        {
            int fid = 0, score = 0;
            int ret = zkfp2.DBIdentify(mDBHandle, CapTmp, ref fid, ref score);

            if (ret == zkfp.ZKFP_ERR_OK)
            {
                var entry = templateEntries.FirstOrDefault(t => t.Fid == fid);

                if (entry != null)
                {
                    Log($"✅ Identificado: EmpleadoId={entry.EmpleadoId}, Score={score}");
                    SendPunchToApi(entry.EmpleadoId);
                    SendToWeb(new
                    {
                        @event = "verify_success",
                        empleadoId = entry.EmpleadoId,
                        fid,
                        score,
                        timestamp = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss")
                    });
                }
                else
                {
                    Log($"⚠️ Huella reconocida (FID={fid}) pero sin empleado asignado.");
                    SendToWeb(new
                    {
                        @event = "verify_failed",
                        message = "Huella reconocida pero sin empleado asociado. Registre nuevamente."
                    });
                }
            }
            else
            {
                Log("❌ Huella no reconocida.");
                SendToWeb(new { @event = "verify_failed", message = "No se reconoció la huella." });
            }
        }

        // =============================================
        // CARGAR TEMPLATES DESDE LA WEB (BD → Memoria)
        // =============================================
        public void LoadTemplatesFromWeb(dynamic data)
        {
            if (mDBHandle == IntPtr.Zero)
            {
                Log("⚠️ No se pueden cargar templates: motor biométrico no iniciado.");
                return;
            }

            try
            {
                templateEntries.Clear();
                zkfp2.DBFree(mDBHandle);
                mDBHandle = zkfp2.DBInit();
                nextFid = 1;

                int loaded = 0;
                int errors = 0;

                foreach (var tpl in data.templates)
                {
                    try
                    {
                        string empleadoId = (string)tpl.empleadoId;
                        string templateB64 = (string)tpl.templateB64;
                        byte[] templateBytes = Convert.FromBase64String(templateB64);
                        int size = templateBytes.Length;
                        int assignedFid = nextFid++;
                        int ret = zkfp2.DBAdd(mDBHandle, assignedFid, templateBytes);

                        if (ret == zkfp.ZKFP_ERR_OK)
                        {
                            templateEntries.Add(new TemplateEntry
                            {
                                Fid = assignedFid,
                                EmpleadoId = empleadoId,
                                Template = templateBytes,
                                TemplateSize = size
                            });
                            loaded++;
                        }
                        else
                        {
                            Log($"⚠️ Error cargando template de empleado {empleadoId}. Código: {ret}");
                            errors++;
                        }
                    }
                    catch (Exception ex)
                    {
                        Log("Error procesando template individual: " + ex.Message);
                        errors++;
                    }
                }

                Log($"📦 Templates cargados: {loaded} OK, {errors} errores. Total en motor: {templateEntries.Count}");
                SendToWeb(new
                {
                    @event = "templates_loaded",
                    count = loaded,
                    errors,
                    message = $"{loaded} huellas cargadas en el motor biométrico."
                });

                StartVerification();
            }
            catch (Exception ex)
            {
                Log("❌ Error cargando templates: " + ex.Message);
                SendToWeb(new { @event = "error", message = "Error al cargar huellas: " + ex.Message });
            }
        }

        // =============================================
        // CANCELAR OPERACIÓN
        // =============================================
        public void CancelOperation()
        {
            IsRegister = false;
            bIdentify = true;
            RegisterCount = 0;
            currentRegisteringUserId = "";
            Log("⏹️ Operación cancelada. Volviendo a modo verificación.");
            SendToWeb(new { @event = "cancelled" });
        }

        // =============================================
        // HTTP: ENVIAR MARCAJE AL NUEVO ENDPOINT
        // =============================================
        private async void SendPunchToApi(string empleadoIdStr)
        {
            int empleadoId;
            if (!int.TryParse(empleadoIdStr, out empleadoId))
            {
                Log($"❌ EmpleadoId inválido: no es un número (valor: '{empleadoIdStr}')");
                return;
            }

            try
            {
                var body = new
                {
                    employee_id = empleadoId,
                    device_id = "ZK001",
                    punch_time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    punch_type = 0
                };

                string json = JsonConvert.SerializeObject(body);
                var content = new StringContent(json, Encoding.UTF8, "application/json");

                using var request = new HttpRequestMessage(HttpMethod.Post, PUNCH_API_URL);
                request.Headers.Add("X-API-Key", PUNCH_API_KEY);
                request.Content = content;

                var response = await httpClient.SendAsync(request);
                string responseBody = await response.Content.ReadAsStringAsync();

                if (response.IsSuccessStatusCode)
                    Log($"📡 Marcaje enviado. Empleado: {empleadoId} → HTTP {(int)response.StatusCode}");
                else
                    Log($"⚠️ API respondió {(int)response.StatusCode}: {responseBody}");
            }
            catch (Exception ex)
            {
                Log($"❌ Error enviando marcaje a API: {ex.Message}");
            }
        }
    }
}
