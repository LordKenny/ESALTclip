namespace ClipForge.EditMaker;

// Streaming radix-2 FFT and spectral flux. BPM and beat grid are estimates, not ground truth.
internal static class MusicAnalyzer
{
    internal static MusicAnalysis Analyze(IEnumerable<float> mono,int sampleRate,CancellationToken token=default)
    {
        const int n=1024,hop=512;
        if(sampleRate<8000||sampleRate>192000)throw new ArgumentOutOfRangeException(nameof(sampleRate));
        var buffer=new float[n];var re=new double[n];var im=new double[n];var prev=new double[n/2];
        var flux=new List<double>();var bass=new List<double>();
        int filled=0;long read=0;
        foreach(float sample in mono)
        {
            if((read++&4095)==0)token.ThrowIfCancellationRequested();
            if(read>sampleRate*300L)break;
            buffer[filled++]=float.IsFinite(sample)?Math.Clamp(sample,-1,1):0;
            if(filled<n)continue;
            for(int i=0;i<n;i++){re[i]=buffer[i]*(0.5-0.5*Math.Cos(2*Math.PI*i/(n-1)));im[i]=0;}
            Fft(re,im);
            double sum=0,low=0;
            for(int i=1;i<n/2;i++)
            {
                double mag=Math.Log(1+Math.Sqrt(re[i]*re[i]+im[i]*im[i]));
                sum+=Math.Max(0,mag-prev[i]);prev[i]=mag;
                if(i*sampleRate/(double)n<=180)low+=mag;
            }
            flux.Add(sum);bass.Add(low);
            Array.Copy(buffer,hop,buffer,0,n-hop);filled=n-hop;
        }
        double step=hop/(double)sampleRate;
        var peaks=new List<MusicMarker>();
        for(int i=1;i<flux.Count-1;i++)
        {
            double average=0;int first=Math.Max(0,i-24),last=Math.Min(flux.Count-1,i+8);
            for(int j=first;j<=last;j++)average+=flux[j];average/=last-first+1;
            if(flux[i]>Math.Max(0.01,average*1.5)&&flux[i]>flux[i-1]&&flux[i]>=flux[i+1]&&(peaks.Count==0||(i*step-peaks[^1].Seconds)>=0.12))
                peaks.Add(new((i+1)*step,flux[i],bass[i]));
        }
        if(peaks.Count<4)return new(null,peaks.ToArray(),[]);
        int min=(int)Math.Round(60/180.0/step),max=(int)Math.Round(60/65.0/step),bestLag=0;double best=0;
        double mean=flux.Average();double energy=flux.Sum(x=>(x-mean)*(x-mean));
        for(int lag=min;lag<=max&&lag<flux.Count/2;lag++)
        {
            double corr=0;for(int i=lag;i<flux.Count;i++)corr+=(flux[i]-mean)*(flux[i-lag]-mean);
            if(energy>0&&corr/energy>best){best=corr/energy;bestLag=lag;}
        }
        if(bestLag==0||best<0.08)return new(null,peaks.ToArray(),[]);
        double period=bestLag*step;int bins=bestLag;var phase=new double[bins];
        foreach(var p in peaks)phase[(int)Math.Round(p.Seconds/step)%bins]+=p.Strength;
        int phaseIndex=Array.IndexOf(phase,phase.Max());var beats=new List<double>();
        for(double t=phaseIndex*step;t<flux.Count*step;t+=period)beats.Add(t);
        return new(Math.Round(60/period,1),peaks.ToArray(),beats.ToArray());
    }
    private static void Fft(double[] re,double[] im)
    {
        int n=re.Length;
        for(int i=1,j=0;i<n;i++)
        {int bit=n>>1;for(; (j&bit)!=0;bit>>=1)j^=bit;j^=bit;if(i<j){(re[i],re[j])=(re[j],re[i]);(im[i],im[j])=(im[j],im[i]);}}
        for(int len=2;len<=n;len<<=1)
        {
            double angle=-2*Math.PI/len;
            for(int start=0;start<n;start+=len)
                for(int j=0;j<len/2;j++)
                {
                    double wr=Math.Cos(angle*j),wi=Math.Sin(angle*j);int a=start+j,b=a+len/2;
                    double tr=wr*re[b]-wi*im[b],ti=wr*im[b]+wi*re[b];
                    re[b]=re[a]-tr;im[b]=im[a]-ti;re[a]+=tr;im[a]+=ti;
                }
        }
    }
}
