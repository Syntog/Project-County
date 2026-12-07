using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    internal sealed class WorkshopDebugHistory : IDisposable
    {
        const int Seconds=30;
        const int MaxLogCharacters=1200;
        static readonly double MillisecondsPerTick=1000d/Stopwatch.Frequency;
        readonly Frame[] frames=new Frame[2048];
        readonly LogEntry[] logs=new LogEntry[256];
        readonly FrameTiming[] graphicsSample=new FrameTiming[1];
        readonly object logLock=new();
        readonly bool graphicsEnabled=FrameTimingManager.IsFeatureEnabled();
        int frameCursor,frameCount,logCursor,logCount;
        ulong lastGraphicsTimestamp;

        struct Frame
        {
            public long utcMilliseconds;
            public int frame,activeWaterTiles;
            public long waterSteps;
            public double elapsed,network,terrain,water,waterMeshes,workshop,solverBatch,cityGrowth,farmGrowth,townViews;
            public FrameTiming graphics;
        }

        struct LogEntry
        {
            public long utcMilliseconds;
            public LogType type;
            public string message,stack;
        }

        public WorkshopDebugHistory()=>Application.logMessageReceivedThreaded+=OnLog;

        public void Dispose()=>Application.logMessageReceivedThreaded-=OnLog;

        void OnLog(string message,string stack,LogType type)
        {
            var entry=new LogEntry{utcMilliseconds=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),type=type,
                message=Trim(message),stack=type==LogType.Log?null:Trim(stack)};
            lock(logLock)
            {
                logs[logCursor]=entry;
                logCursor=(logCursor+1)%logs.Length;
                logCount=Math.Min(logCount+1,logs.Length);
            }
        }

        static string Trim(string text)=>text!=null&&text.Length>MaxLogCharacters?text.Substring(0,MaxLogCharacters):text;

        public void Record(long start,long networkEnd,long terrainStart,long terrainEnd,long waterEnd,long waterMeshesEnd,
            long townsViewEnd,long finish,WaterWorld water,double cityGrowth,double farmGrowth)
        {
            int number=Time.frameCount;
            var sample=new Frame{utcMilliseconds=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                frame=number,elapsed=Time.unscaledDeltaTime*1000d,network=(networkEnd-start)*MillisecondsPerTick,
                terrain=(terrainEnd-terrainStart)*MillisecondsPerTick,water=(waterEnd-terrainEnd)*MillisecondsPerTick,
                waterMeshes=(waterMeshesEnd-waterEnd)*MillisecondsPerTick,workshop=(finish-start)*MillisecondsPerTick,
                activeWaterTiles=water.ActiveCount,waterSteps=water.Steps,solverBatch=water.LastSolverBatchMilliseconds,
                cityGrowth=cityGrowth,farmGrowth=farmGrowth,townViews=(townsViewEnd-waterMeshesEnd)*MillisecondsPerTick};
            if(graphicsEnabled&&number%8==0)
            {
                FrameTimingManager.CaptureFrameTimings();
                if(FrameTimingManager.GetLatestTimings(1,graphicsSample)>0&&
                    graphicsSample[0].frameStartTimestamp!=lastGraphicsTimestamp)
                {
                    lastGraphicsTimestamp=graphicsSample[0].frameStartTimestamp;
                    sample.graphics=graphicsSample[0];
                }
            }
            frames[frameCursor]=sample;
            frameCursor=(frameCursor+1)%frames.Length;
            frameCount=Math.Min(frameCount+1,frames.Length);
        }

        public string RecentLogs(params string[] sensitiveValues)
        {
            long since=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-Seconds*1000;
            LogEntry[] copy;
            lock(logLock)
            {
                copy=new LogEntry[logCount];
                for(int i=0;i<copy.Length;i++)copy[i]=logs[Index(logCursor,logCount,i,logs.Length)];
            }
            var text=new StringBuilder();
            foreach(var entry in copy)
            {
                if(entry.utcMilliseconds<since)continue;
                text.Append(DateTimeOffset.FromUnixTimeMilliseconds(entry.utcMilliseconds).ToString("o"))
                    .Append(' ').Append(entry.type).Append(' ').AppendLine(entry.message);
                if(!string.IsNullOrWhiteSpace(entry.stack))text.AppendLine(entry.stack);
            }
            if(text.Length==0)text.AppendLine("No Unity log messages in the last 30 seconds.");
            return DebugReportPrivacy.Redact(text.ToString(),sensitiveValues);
        }

        public string RecentFrames()
        {
            long since=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-Seconds*1000;
            var text=new StringBuilder("utc_unix_ms,frame,frame_interval_ms,network_pump_ms,terrain_update_ms,water_main_ms,water_mesh_update_ms,workshop_update_ms,active_water_tiles,water_steps,last_water_worker_batch_ms,gpu_sample_ms,cpu_render_thread_sample_ms,graphics_sample_timestamp,slow_frame,city_growth_ms,farm_growth_ms,town_view_ms\n");
            for(int i=0;i<frameCount;i++)
            {
                var f=frames[Index(frameCursor,frameCount,i,frames.Length)];
                if(f.utcMilliseconds<since)continue;
                text.AppendFormat(CultureInfo.InvariantCulture,"{0},{1},{2:F3},{3:F3},{4:F3},{5:F3},{6:F3},{7:F3},{8},{9},",
                    f.utcMilliseconds,f.frame,f.elapsed,f.network,f.terrain,f.water,f.waterMeshes,f.workshop,f.activeWaterTiles,f.waterSteps);
                if(f.activeWaterTiles>0&&f.waterSteps>0)text.Append(f.solverBatch.ToString("F3",CultureInfo.InvariantCulture));
                text.Append(',');
                if(f.graphics.frameStartTimestamp!=0)
                {
                    if(f.graphics.gpuFrameTime>0)text.Append(f.graphics.gpuFrameTime.ToString("F3",CultureInfo.InvariantCulture));
                    text.Append(',');
                    if(f.graphics.cpuRenderThreadFrameTime>0)text.Append(f.graphics.cpuRenderThreadFrameTime.ToString("F3",CultureInfo.InvariantCulture));
                    text.Append(',').Append(f.graphics.frameStartTimestamp);
                }
                else text.Append(",,");
                text.Append(f.elapsed>=33.3?",yes":",");
                text.AppendFormat(CultureInfo.InvariantCulture,",{0:F3},{1:F3},{2:F3}\n",f.cityGrowth,f.farmGrowth,f.townViews);
            }
            return text.ToString();
        }

        static int Index(int cursor,int count,int offset,int length)=>(cursor-count+offset+length)%length;
    }
}
