import {build} from 'esbuild';
import {readFile, mkdir, writeFile} from 'node:fs/promises';

const bundle=await build({
  entryPoints:['viewer.js'],bundle:true,minify:true,write:false,format:'esm',loader:{'.png':'dataurl'}
});
const page=await readFile('preview.html','utf8');
const license=await readFile('node_modules/three/LICENSE','utf8');
await mkdir('dist',{recursive:true});
await writeFile('dist/MaiPlay.html',page.replace('<!-- viewer -->',()=>
  '<!-- three.js\n'+license+'-->\n<script type="module">'+bundle.outputFiles[0].text+'</script>'));
