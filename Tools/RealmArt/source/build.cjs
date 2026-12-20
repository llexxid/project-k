'use strict';
const {execFileSync}=require('node:child_process');
const path=require('node:path');
process.chdir(path.dirname(__dirname));
const run=(file,...args)=>execFileSync(process.execPath,['source/'+file+'.cjs',...args],{stdio:'inherit'});
const gif=(rate,input,output)=>execFileSync(process.env.FFMPEG||'ffmpeg',[
 '-loglevel','error','-y','-framerate',String(rate),'-i','review/'+input+'.png',
 '-filter_complex','split[a][b];[a]palettegen=max_colors=256[p];[b][p]paletteuse=dither=none',
 '-loop','0','review/'+output+'.gif'
],{stdio:'inherit'});
const film=process.argv.includes('--gif');
run('atlas');
run('relics');
run('expedition');
run('check-relics');
run('review-relics');
run('inspect','--verify',...(film?['--film']:[]));
run('audit');
if(film){
 gif(16,'dragon-%03d','AshenCrown');
 gif(8,'catalog-%d','KingdomRelics');
 gif(8,'watch-%d','RebirthEssence');
 gif(8,'mining-%d','NewRelics');
 gif(8,'focus-%d','RelicDetails');
}
