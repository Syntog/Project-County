using System;
using System.Diagnostics;

namespace ProjectCounty.Foundation
{
    public sealed class SimulationClock
    {
        sealed class Rate
        {
            public readonly long Started;
            public readonly double Seconds;
            public readonly int Speed;

            public Rate(long started,double seconds,int speed)
            {
                Started=started;Seconds=seconds;Speed=speed;
            }

            public double Read(long now)=>Seconds+(now-Started)*(double)Speed/Stopwatch.Frequency;
        }

        volatile Rate rate=new(Stopwatch.GetTimestamp(),0,1);
        public int Speed=>rate.Speed;
        public double Seconds=>rate.Read(Stopwatch.GetTimestamp());
        internal event Action SpeedChanged;

        internal void Reset()=>Restore(0);

        internal void Restore(double seconds,int? speed=null)
        {
            if(!double.IsFinite(seconds)||seconds<0)throw new ArgumentOutOfRangeException(nameof(seconds));
            rate=new Rate(Stopwatch.GetTimestamp(),seconds,speed??rate.Speed);
            SpeedChanged?.Invoke();
        }

        internal void SetSpeed(int speed)
        {
            Rate previous=rate;
            if(previous.Speed==speed)return;
            long now=Stopwatch.GetTimestamp();
            rate=new Rate(now,previous.Read(now),speed);
            SpeedChanged?.Invoke();
        }
    }
}
