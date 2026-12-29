namespace OpenRA.Mods.RA2.Content
{
	static class LanImportLanguage
	{
		public const string Head = @"<style>html[lang=""zh-CN""] .bilingual>[lang=""en""],html[lang=""en""] .bilingual>[lang=""zh-CN""]{display:none!important}.bilingual>[lang]{border:0!important;margin:0!important;padding:0!important;color:inherit!important;font-size:inherit!important;font-weight:inherit!important}.language-picker{float:right;background:#283442;color:#eee;border:1px solid #536170;border-radius:3px;padding:7px 10px;font:14px system-ui;margin-left:12px}h1{clear:both}</style><script>(()=>{'use strict';
const key='nukehour-import-language';let saved;try{saved=localStorage.getItem(key)}catch{}
const detected=/^zh(?:-|$)/i.test((navigator.languages&&navigator.languages[0])||navigator.language||'en')?'zh-CN':'en';
let language=saved==='zh-CN'||saved==='en'?saved:detected;
function apply(value){language=value;document.documentElement.lang=value;document.title='NUKE HOUR · '+(location.pathname==='/help'?(value==='zh-CN'?'导入帮助':'Import Help'):(value==='zh-CN'?'从电脑导入':'Computer Import'));const select=document.querySelector('#language-picker');if(select){select.value=value;select.setAttribute('aria-label',value==='zh-CN'?'界面语言':'Interface language');}}
apply(language);
document.addEventListener('DOMContentLoaded',()=>{const select=document.querySelector('#language-picker');apply(language);select.addEventListener('change',()=>{apply(select.value);try{localStorage.setItem(key,language)}catch{}});});
window.addEventListener('languagechange',()=>{let choice;try{choice=localStorage.getItem(key)}catch{}if(choice!=='zh-CN'&&choice!=='en')apply(/^zh(?:-|$)/i.test((navigator.languages&&navigator.languages[0])||navigator.language||'en')?'zh-CN':'en');});
window.addEventListener('storage',event=>{if(event.key===key&&(event.newValue==='zh-CN'||event.newValue==='en'))apply(event.newValue);});
})();</script>";
	}
}
