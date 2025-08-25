using System.IO.Ports;
using System.Net;
using System.Text;
using System.Collections.Concurrent;

class Program
{
    static SerialPort serialPort;
    static ConcurrentQueue<char> uartQueue = new ConcurrentQueue<char>();
    static void Main(string[] args)
    {
        // ---- UART SETUP ----
        string portName = "/dev/ttyACM0";

        // On Windows, check for COM5
        string[] comlist = SerialPort.GetPortNames();
        if (comlist.Contains("COM5"))
        {
            portName = "COM5";
        }

        serialPort = new SerialPort(portName, 115200);
        serialPort.DataReceived += SerialPort_DataReceived;
        serialPort.Open();
        Console.WriteLine("UART opened on " + serialPort.PortName);

        // ---- HTTP SERVER ----
        HttpListener listener = new HttpListener();
        listener.Prefixes.Add("http://localhost:8080/");
        listener.Start();
        Console.WriteLine("Server started at http://localhost:8080/");

        while (true)
        {
            var ctx = listener.GetContext();
            ThreadPool.QueueUserWorkItem(_ => HandleRequest(ctx));
        }
    }

    private static void SerialPort_DataReceived(object sender, SerialDataReceivedEventArgs e)
    {
        while (serialPort.BytesToRead > 0)
        {
            char ch = (char)serialPort.ReadChar();
            uartQueue.Enqueue(ch);
        }
    }

    private static void HandleRequest(HttpListenerContext ctx)
    {
        string path = ctx.Request.Url.AbsolutePath;
        string query = ctx.Request.Url.Query;

        if (path == "/")
        {
            // ---- Serve HTML frontend ----
            string html = @"<!DOCTYPE html>
<html>
<head>
<meta charset='utf-8'>
<title>UART Web Control</title>
</head>
<body style='background-color:#111; color:#eee; font-family:sans-serif; text-align:center; padding-top:50px;'>

  <h1 style='font-size:2em; margin-bottom:40px;'>UART Control</h1>
 <div id='controls'>
    <input 
      type='text' 
      id='numInput' 
      style='font-size:2em; padding:15px; width:200px; text-align:center; border-radius:10px; border:none; outline:none; margin-bottom:20px;' />

    <br/>

    <button 
      onclick='sendStop()' 
      style='font-size:2em; padding:15px 40px; border:none; border-radius:10px; background-color:#ff3b30; color:white; cursor:pointer;'>
      STOP
    </button>
    &nbsp;
    <button 
      onclick='sendStart()' 
      style='font-size:2em; padding:15px 40px; border:none; border-radius:10px; background-color:green; color:white; cursor:pointer;'>
      START
    </button>
  </div>

  <!-- Image container (hidden by default) -->
  <div id='imageContainer' style='display:none;'>
    <img src='/image.png' style='max-width:90%; border-radius:15px; box-shadow:0 0 20px #000;' />
  </div>

  <script>
    async function sendStart() {
      let val = document.getElementById('numInput').value;
      await fetch('/start?count=' + encodeURIComponent(val));
      document.getElementById('numInput').value = '';
    }

    async function sendStop() {
      await fetch('/stop');
    }

    function showImage() {
      document.getElementById('controls').style.display = 'none';
      document.getElementById('imageContainer').style.display = 'block';
    }

    function hideImage() {
      document.getElementById('imageContainer').style.display = 'none';
      document.getElementById('controls').style.display = 'block';
    }

    // Poll server for UART chars
    async function poll() {
      let res = await fetch('/poll');
      let txt = await res.text();
      if (txt.length > 0) {
        if (txt >= '0' && txt <= '9') {
          document.getElementById('numInput').value += txt;
        } else if (txt === 'b') {
          let val = document.getElementById('numInput').value;
          document.getElementById('numInput').value = val.slice(0, -1);
        } else if (txt === 'S') {
          sendStart();
        } else if (txt === 's') {
          sendStop();
        } else if (txt === '@') {
          showImage();
        } else if (txt === '!') {
          hideImage();
        } else {
          console.log(txt);
        }
      }
      setTimeout(poll, 250);
    }
    poll();
  </script>
</body>
</html>";
            Respond(ctx, html, "text/html");
        }
        else if (path == "/start")
        {
            // ---- Send number to UART ----
            var countStr = ctx.Request.QueryString["count"];
            if (!string.IsNullOrEmpty(countStr))
            {
                serialPort.Write($"{countStr}\r\n");
                Console.WriteLine("Sent to UART: " + countStr);
            }
            Respond(ctx, "OK", "text/plain");
        }
        else if (path == "/stop")
        {
            serialPort.Write("s");
            Console.WriteLine("Sent to UART: STOP");
            Respond(ctx, "Stopped", "text/plain");
        }
        else if (path == "/image.png")
        {
            var exeDir = AppDomain.CurrentDomain.BaseDirectory;
            var imgPath = Path.Combine(exeDir, "layout.png");
            byte[] imgBytes = File.ReadAllBytes(imgPath);
            ctx.Response.ContentType = "image/png";
            ctx.Response.ContentLength64 = imgBytes.Length;
            ctx.Response.OutputStream.Write(imgBytes, 0, imgBytes.Length);
            ctx.Response.Close();
        }
        else if (path == "/poll")
        {
            // ---- Return any queued UART digits ----
            StringBuilder sb = new StringBuilder();
            while (uartQueue.TryDequeue(out char ch))
                sb.Append(ch);

            Respond(ctx, sb.ToString(), "text/plain");
        }
        else
        {
            ctx.Response.StatusCode = 404;
            ctx.Response.Close();
        }
    }

    private static void Respond(HttpListenerContext ctx, string text, string contentType)
    {
        byte[] buf = Encoding.UTF8.GetBytes(text);
        ctx.Response.ContentType = contentType;
        ctx.Response.ContentLength64 = buf.Length;
        ctx.Response.OutputStream.Write(buf, 0, buf.Length);
        ctx.Response.Close();
    }
}